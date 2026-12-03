// Profile photo: shrink before upload, and pick which part of the photo stays in the middle of the circle.
(function () {
  'use strict';

  var MAX_SIDE = 1024;

  // Choosing a file shrinks it in the browser (also drops camera metadata) and uploads it straight away.
  var upload = document.querySelector('form[data-photo-upload]');
  if (upload) {
    var input = upload.querySelector('input[type=file]');
    var submit = upload.querySelector('[data-photo-submit]');

    input.addEventListener('change', function () {
      var file = input.files && input.files[0];
      if (!file) return;
      shrink(file).then(function (small) {
        if (small) {
          var transfer = new DataTransfer();
          transfer.items.add(small);
          input.files = transfer.files;
        }
      }).catch(function () {}).then(function () {
        submit.disabled = true;
        upload.submit();
      });
    });
  }

  function shrink(file) {
    if (!window.createImageBitmap || !window.DataTransfer || !window.File) return Promise.resolve(null);
    return createImageBitmap(file, { imageOrientation: 'from-image' }).then(function (bitmap) {
      var scale = Math.min(1, MAX_SIDE / Math.max(bitmap.width, bitmap.height));
      var canvas = document.createElement('canvas');
      canvas.width = Math.max(1, Math.round(bitmap.width * scale));
      canvas.height = Math.max(1, Math.round(bitmap.height * scale));
      var ctx = canvas.getContext('2d');
      ctx.fillStyle = '#fff';
      ctx.fillRect(0, 0, canvas.width, canvas.height);
      ctx.drawImage(bitmap, 0, 0, canvas.width, canvas.height);
      return new Promise(function (resolve) {
        canvas.toBlob(function (blob) {
          resolve(blob ? new File([blob], 'photo.jpg', { type: 'image/jpeg' }) : null);
        }, 'image/jpeg', 0.88);
      });
    });
  }

  // Focus picker: click or tap the photo, or use the arrow keys, to choose the point kept in view.
  var editor = document.querySelector('form[data-photo-editor]');
  if (!editor) return;
  var target = editor.querySelector('.photo-target');
  var image = target.querySelector('img');
  var marker = target.querySelector('.photo-marker');
  var fieldX = editor.querySelector('input[name=x]');
  var fieldY = editor.querySelector('input[name=y]');
  var previews = editor.querySelectorAll('.photo-previews img');
  var centre = editor.querySelector('[data-photo-center]');

  var round = function (v) { return Math.round(Math.max(0, Math.min(100, v))); };

  function setFocus(x, y) {
    x = round(x); y = round(y);
    fieldX.value = x; fieldY.value = y;
    marker.style.left = x + '%'; marker.style.top = y + '%';
    previews.forEach(function (p) { p.style.objectPosition = x + '% ' + y + '%'; });
  }

  var press;
  image.addEventListener('pointerdown', function (e) {
    if (e.isPrimary && e.button === 0) press = { x: e.clientX, y: e.clientY };
  });
  image.addEventListener('click', function (e) {
    var moved = press && Math.hypot(e.clientX - press.x, e.clientY - press.y) > 6;
    press = undefined;
    if (moved) return;
    var box = image.getBoundingClientRect();
    if (!box.width || !box.height) return;
    setFocus(100 * (e.clientX - box.left) / box.width, 100 * (e.clientY - box.top) / box.height);
  });
  image.addEventListener('dragstart', function (e) { e.preventDefault(); });

  var steps = { ArrowLeft: [-1, 0], ArrowRight: [1, 0], ArrowUp: [0, -1], ArrowDown: [0, 1] };
  target.addEventListener('keydown', function (e) {
    var step = steps[e.key];
    if (!step || e.altKey || e.ctrlKey || e.metaKey) return;
    e.preventDefault();
    setFocus(Number(fieldX.value) + step[0], Number(fieldY.value) + step[1]);
  });

  centre.addEventListener('click', function () { setFocus(50, 50); });
})();
