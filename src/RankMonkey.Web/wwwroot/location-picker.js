// Country → state → city picker, filled from /data/locations (see the README there), with an
// optional "Use my current location" that asks the browser for a position and looks up the place.
(function () {
  if (window.rmLocationPicker) return;
  window.rmLocationPicker = true;

  const files = new Map();
  function read(name) {
    if (!files.has(name)) {
      files.set(name, fetch(`/data/locations/${name}.json`).then((r) => {
        if (!r.ok) throw new Error('Location lists could not be loaded. Please retry.');
        return r.json();
      }).catch((e) => { files.delete(name); throw e; }));
    }
    return files.get(name);
  }

  const normalized = (name) => (name || '').normalize('NFD').replace(/\p{M}/gu, '').toLowerCase().replace(/[^\p{L}\p{N}]/gu, '');
  const aliases = { bangalore: 'Bengaluru', bombay: 'Mumbai', calcutta: 'Kolkata', madras: 'Chennai', gurgaon: 'Gurugram', poona: 'Pune' };

  // Long lists get a search box that narrows the select's options. The select itself stays native,
  // so posting, validation and the phone's own picker work as before.
  const SEARCH_MIN = 12;
  const lists = new WeakMap();

  function render(select) {
    const { items, placeholder, search } = lists.get(select);
    const query = normalized(search?.value);
    const current = select.value;
    const shown = query ? items.filter((i) => normalized(i.label).includes(query) || i.value === current) : items;
    select.replaceChildren(...(placeholder === null ? [] : [new Option(placeholder, '')]));
    for (const { value, label } of shown) select.add(new Option(label, value, false, value === current));
    return shown;
  }

  function searchable(select, items, placeholder) {
    let entry = lists.get(select);
    if (!entry) {
      const search = document.createElement('input');
      search.type = 'search';
      search.className = 'location-search';
      search.autocomplete = 'off';
      search.enterKeyHint = 'done';
      const label = select.closest('label')?.querySelector('span')?.textContent.replace(/\s*\(optional\)$/, '') || '';
      search.placeholder = `Search ${label.toLowerCase()}`;
      search.setAttribute('aria-label', `Search ${label.toLowerCase()}`);
      // The label now wraps two controls; keep the select's own name for screen readers.
      if (label) select.setAttribute('aria-label', label);
      select.before(search);
      search.addEventListener('input', () => {
        const shown = render(select).filter((i) => normalized(i.label).includes(normalized(search.value)));
        // One match left: choose it so the next list can load.
        if (search.value && shown.length === 1 && select.value !== shown[0].value) {
          select.value = shown[0].value;
          select.dispatchEvent(new Event('change', { bubbles: true }));
        }
      });
      search.addEventListener('keydown', (e) => { if (e.key === 'Enter') e.preventDefault(); });
      entry = { search };
      lists.set(select, entry);
    }
    entry.items = items;
    entry.placeholder = placeholder;
    entry.search.value = '';
    entry.search.hidden = items.length < SEARCH_MIN;
  }

  function fill(select, items, placeholder, selected) {
    searchable(select, items, placeholder);
    select.replaceChildren(...(placeholder === null ? [] : [new Option(placeholder, '')]));
    for (const { value, label } of items) select.add(new Option(label, value, false, value === selected));
    select.disabled = items.length === 0;
    lists.get(select).search.disabled = select.disabled;
  }

  async function locate() {
    if (!window.isSecureContext || !navigator.geolocation) throw new Error('Your browser can’t share its location here. Choose below.');
    let timer;
    const position = await new Promise((resolve, reject) => {
      timer = setTimeout(() => reject({ code: 3 }), 20000);
      navigator.geolocation.getCurrentPosition(resolve, reject, { enableHighAccuracy: false, timeout: 20000, maximumAge: 600000 });
    }).catch((error) => {
      throw new Error(error.code === 1 ? 'Location permission was denied. Choose below, or allow it in your browser’s site settings.'
        : error.code === 3 ? 'Finding your location took too long. Try again or choose below.'
        : 'Your device couldn’t find its location. Choose below.');
    }).finally(() => clearTimeout(timer));

    // Only the rounded position goes to the lookup service, from the browser; RankMonkey never receives it.
    const query = new URLSearchParams({
      latitude: position.coords.latitude.toFixed(2), longitude: position.coords.longitude.toFixed(2), localityLanguage: 'en',
    });
    const response = await fetch(`https://api.bigdatacloud.net/data/reverse-geocode-client?${query}`,
      { credentials: 'omit', referrerPolicy: 'no-referrer', signal: AbortSignal.timeout(15000) })
      .catch(() => { throw new Error('Couldn’t reach the location service. Choose below.'); });
    if (!response.ok) throw new Error('The location service couldn’t find your place. Choose below.');
    const place = await response.json();
    return {
      countryCode: place.countryCode || '', stateCode: (place.principalSubdivisionCode || '').split('-').at(-1),
      state: place.principalSubdivision || '', city: place.city || place.locality || '',
    };
  }

  function setUp(root) {
    const country = root.querySelector('[data-country]');
    const state = root.querySelector('[data-state-select]');
    const city = root.querySelector('[data-city-select]');
    const locateButton = root.querySelector('[data-locate]');
    const status = root.querySelector('[data-locate-status]');
    let states = [];
    // Any-level pickers choose a whole country or state by leaving the finer fields empty.
    const anyLevel = root.dataset.anyLevel === '1';

    async function loadStates(wantedState, wantedCity) {
      state.disabled = city.disabled = true;
      fill(city, [], anyLevel ? 'Whole country' : 'Pick a state first');
      try {
        states = await read(country.value);
      } catch (e) {
        status.textContent = e.message;
        states = [];
      }
      fill(state, states.map((s) => ({ value: s.code, label: s.name })),
        anyLevel ? 'Whole country' : states.length ? 'Pick a state or region' : 'No states listed', wantedState);
      if (state.value) loadCities(wantedCity);
    }

    function loadCities(wanted) {
      const cities = states.find((s) => s.code === state.value)?.cities || [];
      const match = wanted ? cities.find((c) => normalized(c) === normalized(aliases[normalized(wanted)] || wanted)) : undefined;
      const cityPlaceholder = anyLevel ? (state.value ? 'Whole state' : 'Whole country') : cities.length ? 'Pick a city' : 'No cities listed';
      fill(city, cities.map((c) => ({ value: c, label: c })), cityPlaceholder, match);
      return { found: !!match };
    }

    // Countries come from the server-rendered options; register them for searching.
    const countries = [...country.options].map((o) => ({ value: o.value, label: o.text }));
    const chosenCountry = country.value;
    fill(country, countries, null, chosenCountry);
    country.value = chosenCountry;

    country.addEventListener('change', () => loadStates());
    state.addEventListener('change', () => loadCities());

    if (locateButton) {
      locateButton.hidden = false;
      locateButton.addEventListener('click', async () => {
        locateButton.disabled = true;
        status.textContent = 'Finding your location…';
        try {
          const found = await locate();
          lists.get(country).search.value = '';
          render(country);
          if ([...country.options].some((o) => o.value === found.countryCode)) country.value = found.countryCode;
          else throw new Error('Couldn’t match your country. Choose below.');
          await loadStates();
          const s = states.find((x) => x.code === found.stateCode) || states.find((x) => normalized(x.name) === normalized(found.state));
          if (!s) { status.textContent = 'Found your country. Choose your state and city below.'; return; }
          state.value = s.code;
          const { found: cityFound } = loadCities(found.city);
          status.textContent = cityFound ? 'Check this is right, then save.' : `Found ${s.name}. ${found.city ? `${found.city} isn’t in our list; ` : ''}choose the nearest city below.`;
        } catch (e) {
          status.textContent = e.message;
        } finally {
          locateButton.disabled = false;
        }
      });
    }

    loadStates(root.dataset.state, root.dataset.city);
  }

  function start() { document.querySelectorAll('[data-location-picker]').forEach(setUp); }
  if (document.readyState === 'loading') document.addEventListener('DOMContentLoaded', start); else start();
})();
