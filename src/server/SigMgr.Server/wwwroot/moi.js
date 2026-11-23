// « Mes coordonnées » : fenêtre ouverte par le PC de la personne (menu Démarrer, ou invitation au premier passage).
// La personne complète ou corrige les informations de sa signature ; ce qui vient de l'annuaire est déjà rempli et
// reste modifiable. Page autonome (aucun écran d'administration) : elle ne parle qu'à /api/agent/coordonnees, que le
// programme du PC relaie vers la console avec son identité. Rien n'est envoyé aux PC sans le service communication.

const CSRF = { 'X-SigMgr-Csrf': '1' };

const LABELS = {
  givenName: 'Prénom', surname: 'Nom', jobTitle: 'Fonction', department: 'Service',
  telephone: 'Téléphone (ligne directe)', internalPhone: 'Téléphone interne', mobile: 'Portable',
  street: 'Adresse', postalCode: 'Code postal', city: 'Ville', email: 'Adresse e-mail',
};
const HINTS = {
  telephone: 'Exemple : 04 70 00 00 00', internalPhone: 'Numéro court, par exemple 1234', mobile: 'Exemple : 06 12 34 56 78',
  street: 'Numéro et rue (ou nom du bâtiment)',
};
const GROUPS = [
  ['Vous', ['givenName', 'surname', 'jobTitle', 'department']],
  ['Vos téléphones', ['telephone', 'internalPhone', 'mobile']],
  ['Votre adresse', ['street', 'postalCode', 'city']],
];
const AUTOCOMPLETE = { givenName: 'given-name', surname: 'family-name', jobTitle: 'organization-title', telephone: 'tel', mobile: 'tel', street: 'street-address', postalCode: 'postal-code', city: 'address-level2' };

// ---------- outils ----------

function h(tag, attrs, ...children) {
  const el = document.createElement(tag);
  for (const [key, value] of Object.entries(attrs || {})) {
    if (value === undefined || value === null || value === false) continue;
    if (key === 'text') el.textContent = value;
    else if (key === 'class') el.className = value;
    else if (key.startsWith('on')) el.addEventListener(key.slice(2), value);
    else if (value === true) el.setAttribute(key, '');
    else el.setAttribute(key, String(value));
  }
  for (const child of children.flat(Infinity)) {
    if (child === null || child === undefined || child === false) continue;
    el.append(child instanceof Node ? child : document.createTextNode(String(child)));
  }
  return el;
}

async function call(method, path, body) {
  try {
    const r = await fetch(path, {
      method,
      headers: body === undefined ? CSRF : { ...CSRF, 'Content-Type': 'application/json' },
      body: body === undefined ? undefined : JSON.stringify(body),
      credentials: 'same-origin',
      cache: 'no-store',
    });
    const data = await r.json().catch(() => null);
    return { ok: r.ok, status: r.status, data };
  } catch {
    return { ok: false, status: 0, data: null };
  }
}

const dayText = (iso) => {
  const d = new Date(iso);
  return Number.isNaN(d.getTime()) ? '' : d.toLocaleDateString('fr-FR', { day: 'numeric', month: 'long', year: 'numeric' });
};

// ---------- état ----------

const main = document.getElementById('moi');
const state = { data: null, index: 0, form: null, saved: '', previewTimer: null, previewToken: 0, saving: false };

const snapshot = (form) => JSON.stringify({ f: form.fields, h: [...form.hidden].sort(), e: form.email });
const dirty = () => Boolean(state.form) && snapshot(state.form) !== state.saved;
const person = () => state.data.people[state.index];

function formFor(p) {
  return { fields: { ...p.fields }, hidden: new Set(p.hidden || []), email: p.email || p.accountEmail };
}

function request() {
  const p = person();
  return { account: p.account, fields: state.form.fields, hidden: [...state.form.hidden], email: state.form.email };
}

// ---------- chargement ----------

async function load() {
  const r = await call('GET', '/api/agent/coordonnees');
  if (!r.ok) {
    main.replaceChildren(problem(r.status === 403 || r.status === 401
      ? 'Ouvrez « Mes coordonnées » depuis le menu Démarrer de votre PC.'
      : 'La console de signatures ne répond pas. Réessayez dans un instant ; si cela continue, prévenez le service informatique.',
    r.status === 403 || r.status === 401 ? null : load));
    return;
  }
  state.data = r.data;
  const people = state.data.people || [];
  if (!people.length) {
    main.replaceChildren(problem('Aucun compte Outlook n\'a encore été trouvé sur ce PC. Ouvrez Outlook une fois, puis rouvrez cette fenêtre.', load));
    return;
  }
  // Le compte invité en premier : celui dont la fiche est absente ou incomplète.
  const first = people.findIndex((p) => !p.known || !p.fields.telephone || !p.fields.jobTitle);
  state.index = first >= 0 ? first : 0;
  start();
}

function problem(text, retry) {
  return h('section', { class: 'moi-card moi-problem', role: 'alert' },
    h('h1', { text: 'Mes coordonnées' }), h('p', { text }),
    retry ? h('button', { type: 'button', onclick: retry, text: 'Réessayer' }) : null);
}

function start() {
  state.form = formFor(person());
  state.saved = snapshot(state.form);
  draw();
}

// ---------- affichage ----------

function draw() {
  const p = person();
  const people = state.data.people;
  const org = (state.data.organisation || '').trim();
  // Fenêtre ouverte d'elle-même par le PC (fiche absente ou incomplète) : on dit pourquoi.
  const invited = new URLSearchParams(location.search).get('invitation') === '1';
  const head = h('header', { class: 'moi-head' },
    h('p', { class: 'moi-org', text: org ? org + ' — votre signature e-mail' : 'Votre signature e-mail' }),
    h('h1', { text: 'Mes coordonnées' }),
    invited ? h('p', { class: 'moi-invite', id: 'moi-invite', text: 'Il manque des informations pour votre signature. Prenez une minute pour les vérifier : cette fenêtre ne s\'ouvrira plus d\'elle-même. Vous la retrouverez dans le menu Démarrer, « Mes coordonnées (signature) ».' }) : null,
    h('p', { class: 'moi-intro', text: p.known
      ? 'Ces informations apparaissent dans votre signature Outlook. Celles de l\'annuaire sont déjà remplies : corrigez ce qui ne va pas, complétez ce qui manque.'
      : 'Vous n\'êtes pas encore dans l\'annuaire : remplissez vos informations, elles serviront à votre signature Outlook.' }));

  const chooser = people.length > 1 ? h('div', { class: 'moi-field moi-account' },
    h('label', { for: 'moi-account', text: 'Compte Outlook' }),
    (() => {
      const select = h('select', { id: 'moi-account' }, people.map((x, i) => h('option', { value: String(i), selected: i === state.index, text: x.account + (x.known ? '' : ' (pas encore dans l\'annuaire)') })));
      select.addEventListener('change', () => {
        if (dirty() && !window.confirm('Vos modifications ne sont pas enregistrées. Changer de compte quand même ?')) { select.value = String(state.index); return; }
        state.index = Number(select.value);
        start();
      });
      return select;
    })()) : null;

  if (!p.canEdit) {
    main.replaceChildren(head, chooser || '', h('section', { class: 'moi-card' }, h('p', { text: 'Ce compte est une boîte partagée : ses informations se modifient dans la console, par le service communication.' })));
    return;
  }

  const form = h('form', { class: 'moi-form', id: 'moi-form', novalidate: true, onsubmit: (e) => { e.preventDefault(); save(); } },
    GROUPS.map(([title, keys]) => h('fieldset', { class: 'moi-card' },
      h('legend', { text: title }),
      title === 'Votre adresse' ? addressPicker() : null,
      h('div', { class: 'moi-grid' + (title === 'Votre adresse' ? ' moi-grid-address' : '') }, keys.map(fieldRow)))),
    h('fieldset', { class: 'moi-card' },
      h('legend', { text: 'Votre adresse e-mail' }),
      emailRow()));

  const preview = h('section', { class: 'moi-card moi-preview', 'aria-labelledby': 'moi-preview-title' },
    h('h2', { id: 'moi-preview-title', text: 'Votre signature avec ces informations' }),
    h('div', { id: 'moi-preview-body' }));

  const actions = h('footer', { class: 'moi-actions' },
    h('div', { id: 'moi-message', class: 'moi-message', role: 'status' }),
    h('div', { class: 'moi-buttons' },
      h('button', { type: 'button', class: 'moi-secondary', id: 'moi-close', text: 'Fermer', onclick: close }),
      h('button', { type: 'submit', form: 'moi-form', class: 'moi-primary', id: 'moi-save', text: 'Enregistrer' })));

  main.replaceChildren(...[head, chooser, form, preview, actions].filter(Boolean));
  drawPreview(p.preview);
}

function fieldRow(key) {
  const id = 'moi-' + key;
  const input = h('input', {
    id, name: key, type: key === 'telephone' || key === 'internalPhone' || key === 'mobile' ? 'tel' : 'text',
    value: state.form.fields[key] || '', maxlength: 100, autocomplete: AUTOCOMPLETE[key] || 'off',
    list: key === 'department' && (state.data.suggestions.departments || []).length ? 'moi-departments' : null,
    'aria-describedby': id + '-note',
  });
  const note = h('p', { class: 'moi-note', id: id + '-note' });
  const error = h('p', { class: 'moi-error', id: id + '-error', hidden: true });
  const refresh = () => originNote(note, key, input.value);
  input.addEventListener('input', () => {
    state.form.fields[key] = input.value;
    error.hidden = true;
    input.removeAttribute('aria-invalid');
    refresh();
    changed();
  });
  refresh();
  const show = (key === 'internalPhone' || key === 'mobile') ? (() => {
    const box = h('input', { type: 'checkbox', id: id + '-show', checked: !state.form.hidden.has(key) });
    box.addEventListener('change', () => { if (box.checked) state.form.hidden.delete(key); else state.form.hidden.add(key); changed(); });
    return h('label', { class: 'moi-check', for: id + '-show' }, box, h('span', { text: 'Afficher dans ma signature' }));
  })() : null;
  const datalist = key === 'department' && (state.data.suggestions.departments || []).length
    ? h('datalist', { id: 'moi-departments' }, state.data.suggestions.departments.map((d) => h('option', { value: d }))) : null;
  return h('div', { class: 'moi-field' + (key === 'street' ? ' moi-wide' : ''), 'data-field': key },
    h('label', { for: id, text: LABELS[key] }),
    HINTS[key] ? h('span', { class: 'moi-hint', text: HINTS[key] }) : null,
    input, datalist, show, error, note);
}

// D'où vient la valeur : l'annuaire (pré-rempli), une correction de la personne ou du service communication.
function originNote(note, key, value) {
  const p = person();
  const o = (p.origins || {})[key] || {};
  const initial = (p.fields || {})[key] || '';
  const parts = [];
  if (value !== initial && (o.from === 'ad' || o.from === 'fichier')) {
    parts.push('Votre correction sera gardée, même si l\'annuaire n\'est pas encore à jour.');
  } else if (o.from === 'ad') {
    parts.push(initial ? 'Repris de l\'annuaire informatique : modifiable si ce n\'est pas à jour.' : '');
  } else if (o.from === 'fichier') {
    parts.push(initial ? 'Repris de la liste du personnel : modifiable.' : '');
  } else if (o.from === 'personne') {
    parts.push('Corrigé par vous' + (o.at ? ' le ' + dayText(o.at) : '') + '.');
  } else if (o.from === 'console') {
    parts.push('Corrigé par le service communication' + (o.at ? ' le ' + dayText(o.at) : '') + '.');
  }
  const children = [parts.filter(Boolean).join(' ')];
  if (o.sourceValue && value !== o.sourceValue && (o.from === 'personne' || o.from === 'console')) {
    children.push(' Annuaire : « ' + o.sourceValue + ' » — ',
      h('button', { type: 'button', class: 'moi-link', 'data-reprendre': key, text: 'Reprendre cette valeur', onclick: () => {
        const input = document.getElementById('moi-' + key);
        input.value = o.sourceValue;
        input.dispatchEvent(new Event('input'));
        input.focus();
      } }));
  }
  note.replaceChildren(...children);
}

function addressPicker() {
  const list = (state.data.suggestions.addresses || []);
  if (!list.length) return null;
  const text = (a) => [a.street, [a.postalCode, a.city].filter(Boolean).join(' ')].filter(Boolean).join(', ');
  const select = h('select', { id: 'moi-address-pick' },
    h('option', { value: '', text: 'Choisir une adresse connue…' }),
    list.map((a, i) => h('option', { value: String(i), text: text(a) })));
  select.addEventListener('change', () => {
    const a = list[Number(select.value)];
    if (!a) return;
    for (const [key, value] of [['street', a.street], ['postalCode', a.postalCode], ['city', a.city]]) {
      const input = document.getElementById('moi-' + key);
      input.value = value || '';
      input.dispatchEvent(new Event('input'));
    }
    select.value = '';
  });
  return h('div', { class: 'moi-field moi-pick' }, h('label', { for: 'moi-address-pick', text: 'Adresses déjà utilisées dans votre organisation' }), select,
    h('p', { class: 'moi-note', text: 'Choisissez-en une pour remplir les champs, ou tapez la vôtre.' }));
}

function emailRow() {
  const p = person();
  const input = h('input', { id: 'moi-email', type: 'email', value: state.form.email, maxlength: 254, autocomplete: 'email', 'aria-describedby': 'moi-email-note' });
  const error = h('p', { class: 'moi-error', id: 'moi-email-error', hidden: true });
  input.addEventListener('input', () => { state.form.email = input.value; error.hidden = true; input.removeAttribute('aria-invalid'); changed(); });
  return h('div', { class: 'moi-field moi-wide', 'data-field': 'email' },
    h('label', { for: 'moi-email', text: 'Adresse affichée dans votre signature' }),
    input, error,
    h('p', { class: 'moi-note', id: 'moi-email-note', text: 'Votre compte Outlook reste ' + p.accountEmail + ' : seule l\'adresse affichée change.' }));
}

// ---------- aperçu ----------

function changed() {
  const message = document.getElementById('moi-message');
  if (message && message.dataset.kind === 'ok') { message.replaceChildren(); message.dataset.kind = ''; }
  clearTimeout(state.previewTimer);
  state.previewTimer = setTimeout(refreshPreview, 450);
}

async function refreshPreview() {
  const token = ++state.previewToken;
  const r = await call('POST', '/api/agent/coordonnees/apercu', request());
  if (token !== state.previewToken) return;
  if (r.ok) drawPreview(r.data);
}

function drawPreview(preview) {
  const holder = document.getElementById('moi-preview-body');
  if (!holder) return;
  const kind = preview ? preview.kind : 'indisponible';
  if (kind === 'personnelle') {
    holder.replaceChildren(h('p', { class: 'moi-note', text: 'Vous gardez votre propre signature, écrite dans Outlook : ces informations ne la changent pas. Elles serviront si le service communication vous donne une signature commune.' }));
    return;
  }
  if (kind === 'aucune') {
    holder.replaceChildren(h('p', { class: 'moi-note', text: 'Aucune signature n\'est prévue pour ce compte.' }));
    return;
  }
  if (kind === 'indisponible' || !preview.html) {
    holder.replaceChildren(h('p', { class: 'moi-note', text: 'Aperçu indisponible pour le moment.' }));
    return;
  }
  const personal = kind === 'complement'
    ? '<div style="border:1px dashed #9aa4b2;border-radius:6px;padding:8px 10px;margin:0 0 8px;color:#6b7686;font-size:12px">Votre signature personnelle, écrite dans Outlook (conservée telle quelle)</div>' : '';
  const doc = '<!doctype html><html><head><meta charset="utf-8"></head><body style="margin:12px;font-family:Arial,sans-serif">'
    + '<p style="color:#555;font-size:13px;margin:0 0 12px">Bonjour,<br><br>…<br><br>Cordialement,</p>' + personal + preview.html + '</body></html>';
  const frame = h('iframe', { class: 'moi-frame', sandbox: 'allow-same-origin', title: 'Aperçu de votre signature', srcdoc: doc, tabindex: '-1' });
  frame.addEventListener('load', () => {
    const d = frame.contentDocument && frame.contentDocument.documentElement;
    if (!d) return;
    if (frame.clientWidth > 0 && d.scrollWidth > frame.clientWidth + 2) frame.contentDocument.body.style.zoom = String(Math.max(0.4, frame.clientWidth / d.scrollWidth));
    frame.style.height = (d.scrollHeight + 8) + 'px';
  });
  holder.replaceChildren(frame, h('p', { class: 'moi-note', text: (preview.templateName ? 'Signature « ' + preview.templateName + ' », choisie par le service communication. ' : '')
    + 'Une information n\'apparaît que si cette signature la prévoit (par exemple le téléphone interne).' }));
}

// ---------- enregistrement ----------

async function save() {
  if (state.saving) return;
  state.saving = true;
  const button = document.getElementById('moi-save');
  button.disabled = true;
  button.textContent = 'Enregistrement…';
  const r = await call('PUT', '/api/agent/coordonnees', request());
  state.saving = false;
  button.disabled = false;
  button.textContent = 'Enregistrer';
  const message = document.getElementById('moi-message');
  if (!r.ok) {
    const text = (r.data && r.data.message) || 'Enregistrement impossible : la console ne répond pas. Réessayez dans un instant.';
    const field = r.data && r.data.field;
    const error = field && document.getElementById('moi-' + field + '-error');
    if (error) {
      error.textContent = text;
      error.hidden = false;
      const input = document.getElementById('moi-' + field);
      input.setAttribute('aria-invalid', 'true');
      input.focus();
    }
    message.dataset.kind = 'error';
    message.replaceChildren(h('p', { class: 'moi-error-box', text: error ? 'Une information est à corriger.' : text }));
    return;
  }
  state.data.people[state.index] = r.data.person;
  state.form = formFor(r.data.person);
  state.saved = snapshot(state.form);
  draw();
  const done = document.getElementById('moi-message');
  done.dataset.kind = 'ok';
  done.replaceChildren(h('p', { class: 'moi-ok-box', id: 'moi-saved', tabindex: '-1' },
    h('strong', { text: 'Enregistré. ' }),
    'Votre signature sera mise à jour sur votre PC au prochain envoi du service communication. Vous pouvez fermer cette fenêtre.'));
  document.getElementById('moi-saved').focus();
}

async function close() {
  if (dirty() && !window.confirm('Vos modifications ne sont pas enregistrées. Fermer quand même ?')) return;
  state.saved = state.form ? snapshot(state.form) : '';
  await call('POST', '/fermer', {});
  window.close();
  // Si le navigateur garde la fenêtre ouverte : le dire simplement.
  main.replaceChildren(h('section', { class: 'moi-card' }, h('h1', { text: 'Mes coordonnées' }), h('p', { text: 'Vous pouvez fermer cette fenêtre.' })));
}

window.addEventListener('beforeunload', (e) => { if (dirty()) { e.preventDefault(); e.returnValue = ''; } });
// Signe de vie pour le programme du PC (il s'arrête quand la fenêtre est fermée).
setInterval(() => { call('POST', '/vivant', {}); }, 60000);

load();
