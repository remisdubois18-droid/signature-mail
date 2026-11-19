// Console Signature Manager — JavaScript natif, sans dépendance.
// Règle de sécurité : aucune donnée n'est insérée via innerHTML ; tout passe par textContent / attributs.
// Le HTML des signatures (déjà assaini par le serveur) n'est affiché que dans une iframe « sandbox ».

const CSRF_HEADER = 'X-SigMgr-Csrf';
const FIELDS = [
  ['displayName', 'Nom affiché'], ['givenName', 'Prénom'], ['surname', 'Nom'], ['jobTitle', 'Fonction'],
  ['department', 'Service'], ['company', 'Société'], ['email', 'E-mail'], ['telephone', 'Téléphone'],
  ['mobile', 'Mobile'], ['office', 'Bureau'], ['street', 'Adresse'], ['postalCode', 'Code postal'],
  ['city', 'Ville'], ['country', 'Pays'], ['website', 'Site web'],
];
const FONTS = [
  'Arial, Helvetica, sans-serif', 'Calibri, Arial, sans-serif', 'Verdana, Geneva, sans-serif',
  'Tahoma, Geneva, sans-serif', 'Trebuchet MS, Arial, sans-serif', 'Georgia, serif', 'Times New Roman, Times, serif',
];
const BLOCK_TYPES = {
  text: 'Texte',
  field: 'Ligne « libellé : valeur »',
  image: 'Image / logo',
  separator: 'Séparateur',
  spacer: 'Espace',
  links: 'Liens',
  disclaimer: 'Mentions légales',
  columns: 'Colonnes',
};
const LINK_KINDS = { None: 'Pas de lien', Phone: 'Téléphone', Email: 'E-mail', Url: 'Site web' };

const state = { status: null, directory: [], templates: [], rules: [], lastInput: null };

// ---------- utilitaires ----------

function h(tag, props = {}, ...children) {
  const el = document.createElement(tag);
  for (const [key, value] of Object.entries(props)) {
    if (value === undefined || value === null || value === false) continue;
    if (key === 'class') el.className = value;
    else if (key === 'text') el.textContent = value;
    else if (key.startsWith('on')) el.addEventListener(key.slice(2).toLowerCase(), value);
    else if (key === 'value') el.value = value;
    else if (key === 'checked') el.checked = Boolean(value);
    else el.setAttribute(key, value === true ? '' : String(value));
  }
  for (const child of children.flat()) {
    if (child === null || child === undefined || child === false) continue;
    el.append(child instanceof Node ? child : document.createTextNode(String(child)));
  }
  return el;
}

async function api(method, path, body, raw = false) {
  const options = { method, headers: {} };
  if (method !== 'GET') options.headers[CSRF_HEADER] = '1';
  if (body !== undefined) {
    if (raw) {
      options.body = body;
    } else {
      options.headers['Content-Type'] = 'application/json';
      options.body = JSON.stringify(body);
    }
  }
  const response = await fetch(path, options);
  const text = await response.text();
  let data = null;
  try { data = text ? JSON.parse(text) : null; } catch { data = { message: text }; }
  return { ok: response.ok, status: response.status, data };
}

let toastTimer;
function toast(message, isError = false) {
  const el = document.getElementById('toast');
  el.textContent = message;
  el.className = isError ? 'error' : '';
  el.hidden = false;
  clearTimeout(toastTimer);
  toastTimer = setTimeout(() => { el.hidden = true; }, 5000);
}

function debounce(fn, delay) {
  let timer;
  return (...args) => { clearTimeout(timer); timer = setTimeout(() => fn(...args), delay); };
}

function issuesList(issues) {
  if (!issues || issues.length === 0) return h('div', { class: 'ok-box', text: 'Aucun problème détecté.' });
  return h('ul', { class: 'issues' }, issues.map((i) => {
    const severity = String(i.severity).toLowerCase();
    const where = i.location || i.subject || i.ruleId || '';
    return h('li', { class: severity === 'error' ? 'error' : 'warning' },
      (severity === 'error' ? 'Erreur' : 'Attention') + (where ? ' — ' + where : '') + ' : ' + i.message);
  }));
}

// Images envoyées depuis le PC : « asset:… » dans la signature, servies par la console pour l'aperçu.
function showAssets(html) {
  return (html || '').replace(/(["'])asset:([0-9a-f]{32}\.(?:png|jpg|gif))\1/g, '$1/api/assets/$2$1');
}

// Envoie une image choisie sur le PC ; renvoie { source, width, height } ou null (message déjà affiché).
async function uploadImage(file) {
  if (!file) return null;
  if (file.size > 1024 * 1024) { toast('Image trop volumineuse (1 Mo au plus) : réduisez-la avant de l\'envoyer.', true); return null; }
  const r = await api('POST', '/api/assets', file, true);
  if (!r.ok) { toast((r.data && r.data.message) || 'Image refusée.', true); return null; }
  return r.data;
}

// Taille d'affichage raisonnable pour une signature (largeur 200 px au plus, proportions conservées).
function fitImage(width, height, maxWidth = 200, maxHeight = 400) {
  const ratio = Math.min(1, maxWidth / width, maxHeight / height);
  return { widthPx: Math.max(1, Math.round(width * ratio)), heightPx: Math.max(1, Math.round(height * ratio)) };
}

function imagePicker(onPicked, label) {
  const input = h('input', { type: 'file', accept: 'image/png,image/jpeg,image/gif', hidden: true });
  input.addEventListener('change', async () => {
    const result = await uploadImage(input.files[0]);
    input.value = '';
    if (result) onPicked(result);
  });
  return h('span', {}, input, h('button', { type: 'button', class: 'small', onclick: () => input.click(), text: label }));
}

function previewFrame(html) {
  html = showAssets(html);
  const doc = '<!doctype html><html><head><meta charset="utf-8"></head><body style="margin:12px;font-family:Arial,sans-serif">'
    + '<p style="color:#555;font-size:13px;margin:0 0 12px">Bonjour,<br><br>Voici les éléments demandés.<br><br>Cordialement,</p>'
    + (html || '<p style="color:#999">Aucune signature.</p>') + '</body></html>';
  // « allow-same-origin » sans « allow-scripts » : aucun script ne peut s'exécuter dans l'aperçu,
  // mais la console peut mesurer la hauteur du contenu pour afficher la signature en entier.
  const frame = h('iframe', { class: 'preview-frame', sandbox: 'allow-same-origin', title: 'Aperçu de la signature', srcdoc: doc });
  frame.addEventListener('load', () => {
    const body = frame.contentDocument && frame.contentDocument.documentElement;
    if (body) frame.style.height = (body.scrollHeight + 8) + 'px';
  });
  return frame;
}

function groupsFromDirectory() {
  return [...new Set(state.directory.flatMap((p) => p.groups || []))].sort((a, b) => a.localeCompare(b, 'fr'));
}

function personName(p) {
  return (p.fields && p.fields.displayName) || p.email;
}

async function refreshStatus() {
  const res = await api('GET', '/api/status');
  if (!res.ok) return;
  state.status = res.data;
  const s = res.data;
  document.getElementById('status-line').textContent =
    (s.lastPublishedVersion > 0 ? 'Version publiée : ' + s.lastPublishedVersion : 'Jamais publié')
    + ' · ' + s.persons + ' personnes · ' + s.templates + ' modèles · ' + s.rules + ' règles';
}

async function loadAll() {
  const [directory, templates, rules] = await Promise.all([api('GET', '/api/directory'), api('GET', '/api/templates'), api('GET', '/api/rules')]);
  state.directory = directory.data || [];
  state.templates = templates.data || [];
  state.rules = (rules.data && rules.data.rules) || [];
}

// ---------- navigation ----------

const views = { result: renderResult, simulator: renderSimulator, templates: renderTemplates, rules: renderRules, directory: renderDirectory, publications: renderPublications, agents: renderAgents };
let viewTimer = null;
let previewDate = '';

function isoToday() {
  const d = new Date();
  return d.getFullYear() + '-' + String(d.getMonth() + 1).padStart(2, '0') + '-' + String(d.getDate()).padStart(2, '0');
}

function frDate(iso) {
  const [y, m, d] = iso.split('-');
  return d + '/' + m + '/' + y;
}

async function navigate() {
  clearInterval(viewTimer);
  viewTimer = null;
  const [name, arg] = (location.hash.replace(/^#\/?/, '') || 'result').split('/');
  const view = views[name] ? name : 'result';
  document.querySelectorAll('.nav-item').forEach((b) => {
    if (b.dataset.view === view) b.setAttribute('aria-current', 'page'); else b.removeAttribute('aria-current');
  });
  const main = document.getElementById('view');
  main.replaceChildren(h('p', { class: 'muted', text: 'Chargement…' }));
  await loadAll();
  await views[view](main, arg ? decodeURIComponent(arg) : undefined);
  main.focus();
}

// ---------- vue : qui reçoit quoi ----------

async function renderResult(main) {
  const day = previewDate || isoToday();
  const dateQuery = '&date=' + day;
  const res = await api('GET', '/api/assignments?' + dateQuery.slice(1));
  const detail = h('div', { class: 'card stack' }, h('p', { class: 'muted', text: 'Cliquez sur une personne pour voir sa signature.' }));
  const dateInput = h('input', { type: 'date', id: 'result-date', value: day });
  dateInput.addEventListener('change', () => { previewDate = dateInput.value; navigate(); });
  const changes = (res.data && res.data.scheduledChanges) || [];
  const head = h('div', { class: 'page-head' },
    h('div', {}, h('h1', { text: 'Qui reçoit quoi' }),
      h('p', { class: 'muted', text: 'Résultat des règles actuelles, avant publication. Rien n\'est envoyé tant que vous n\'avez pas publié.' }),
      changes.length ? h('p', { class: 'small-text' }, 'Signatures temporaires : changements le ',
        changes.flatMap((c, i) => [i ? ', ' : '', h('a', { href: '#/result', class: 'date-link', onclick: (e) => { e.preventDefault(); previewDate = c; navigate(); }, text: frDate(c) })])) : null),
    h('div', {}, h('label', { for: 'result-date', text: 'À la date du' }), dateInput));
  if (!res.data || !res.data.ok) {
    main.replaceChildren(head, h('div', { class: 'card stack' }, h('h2', { text: 'Corrections nécessaires avant publication' }), issuesList(res.data && res.data.issues)));
    return;
  }

  const rows = res.data.rows;
  const tbody = h('tbody');
  for (const row of rows) {
    const tr = h('tr', { class: 'selectable', tabindex: '0' },
      h('td', {}, h('strong', { text: row.displayName }), h('div', { class: 'muted small-text', text: row.address })),
      h('td', { class: 'small-text', text: row.ruleName }),
      h('td', {}, row.action === 'NoSignature' ? h('span', { class: 'pill none', text: 'Aucune signature' }) : row.templateName),
      h('td', {}, row.action === 'NoSignature' ? '' : h('span', { class: 'pill' + (row.lock === 'Enforced' ? ' enforced' : ''), text: row.lock === 'Enforced' ? 'Imposée' : 'Remplie seulement' })));
    const select = async () => {
      tbody.querySelectorAll('tr').forEach((r) => r.classList.remove('selected'));
      tr.classList.add('selected');
      const sig = await api('GET', '/api/signature?address=' + encodeURIComponent(row.address) + dateQuery);
      detail.replaceChildren(
        h('div', { class: 'detail-head' },
          h('h2', { text: row.displayName + ' — ' + row.address }),
          h('a', { class: 'button-link', href: '#/simulator/' + encodeURIComponent(row.address), text: 'Tester avec cette personne' })),
        previewFrame(sig.data && sig.data.html),
        h('h3', { text: 'Version texte' }),
        h('pre', { class: 'preview-text', text: (sig.data && sig.data.text) || '—' }));
    };
    tr.addEventListener('click', select);
    tr.addEventListener('keydown', (e) => { if (e.key === 'Enter' || e.key === ' ') { e.preventDefault(); select(); } });
    tbody.append(tr);
  }

  const warnings = res.data.warnings && res.data.warnings.length ? h('div', { class: 'card' }, h('h3', { text: 'Points d\'attention' }), issuesList(res.data.warnings)) : null;
  main.replaceChildren(head, h('div', { class: 'grid-2' },
    h('div', { class: 'stack' },
      h('div', { class: 'table-wrap' }, h('table', {},
        h('thead', {}, h('tr', {}, h('th', { text: 'Personne' }), h('th', { text: 'Règle appliquée' }), h('th', { text: 'Modèle' }), h('th', { text: 'Verrouillage' }))),
        tbody)),
      warnings),
    detail));
  if (rows.length) tbody.querySelector('tr').click();
}

// ---------- vue : tester la passerelle ----------

const SCENARIOS = [
  { id: 'new', label: 'Nouveau message', help: 'L\'utilisateur écrit sans mettre de signature.' },
  { id: 'modified', label: 'Signature modifiée à la main', help: 'L\'utilisateur a retouché sa signature (titre changé).' },
  { id: 'outlook', label: 'Ancienne signature choisie dans Outlook', help: 'L\'utilisateur a effacé la signature officielle et choisi son ancienne signature dans le menu « Signature » d\'Outlook.' },
  { id: 'handwritten', label: 'Signature tapée à la main', help: 'L\'utilisateur a écrit sa propre signature sous « Cordialement » (autre titre, autre numéro).' },
  { id: 'reply', label: 'Réponse à un client', help: 'Réponse avec l\'historique du message d\'origine.' },
  { id: 'protected', label: 'Message signé numériquement', help: 'Message protégé (S/MIME) : il ne doit jamais être modifié.' },
];
const UNKNOWN_SENDER = 'inconnu@ailleurs.example';

function mailFrame(html, title) {
  html = showAssets(html);
  // Styles en attribut uniquement : la politique de sécurité de la console (héritée par l'aperçu) interdit les blocs <style>.
  const doc = '<meta charset="utf-8"><body style="margin:12px 14px;font-family:Arial,Helvetica,sans-serif;font-size:14px;color:#222;background:#fff">' + html;
  const frame = h('iframe', { class: 'mail-frame', sandbox: 'allow-same-origin', title, srcdoc: doc });
  frame.addEventListener('load', () => {
    const root = frame.contentDocument && frame.contentDocument.documentElement;
    if (root) frame.style.height = Math.max(140, root.scrollHeight + 6) + 'px';
  });
  return frame;
}

function mailView(message, title) {
  if (message && message.html) return mailFrame(message.html, title);
  return h('pre', { class: 'preview-text mail-text', text: (message && message.text) || '—' });
}

async function renderSimulator(main, preselected) {
  const people = state.directory.filter((p) => p.enabled !== false);
  const sender = h('select', { id: 'sim-sender' },
    people.map((p) => h('option', { value: p.email, text: personName(p) + ' — ' + p.email })),
    h('option', { value: UNKNOWN_SENDER, text: 'Personne hors annuaire — ' + UNKNOWN_SENDER }));
  if (preselected && [...sender.options].some((o) => o.value === preselected)) sender.value = preselected;
  const format = h('select', { id: 'sim-format' }, h('option', { value: 'html', text: 'Mis en forme (HTML)' }), h('option', { value: 'text', text: 'Texte brut' }));
  const subject = h('input', { type: 'text', id: 'sim-subject', value: 'Votre demande' });
  const sendDate = h('input', { type: 'date', id: 'sim-date', value: previewDate || isoToday() });
  const message = h('textarea', { id: 'sim-message', rows: '5' });
  message.value = 'Bonjour Monsieur Durand,\n\nVous trouverez ci-dessous les informations demandées.\n\nBien cordialement,';
  const scenarioList = h('div', { class: 'scenarios', role: 'radiogroup', 'aria-label': 'Situation' },
    SCENARIOS.map((s, i) => h('label', { class: 'scenario' },
      h('input', { type: 'radio', name: 'sim-scenario', value: s.id, checked: i === 0 }),
      h('span', {}, h('strong', { text: s.label }), h('span', { class: 'muted small-text', text: s.help })))));
  const result = h('div', { class: 'stack sim-result', 'aria-live': 'polite' }, h('p', { class: 'muted', text: 'Simulation en cours…' }));

  let sequence = 0;
  const run = async () => {
    const id = ++sequence;
    const body = {
      from: sender.value,
      scenario: (scenarioList.querySelector('input:checked') || {}).value || 'new',
      format: format.value,
      subject: subject.value,
      message: message.value,
      date: sendDate.value || null,
    };
    const res = await api('POST', '/api/gateway/simulate', body);
    if (id !== sequence) return; // une saisie plus récente a déjà relancé la simulation
    if (!res.ok) {
      result.replaceChildren(h('div', { class: 'card' }, h('ul', { class: 'issues' }, h('li', { class: 'error', text: (res.data && res.data.message) || 'Simulation impossible.' }))));
      return;
    }
    if (!res.data.ok) {
      result.replaceChildren(h('div', { class: 'card stack' }, h('h2', { text: 'Corrigez d\'abord ces erreurs' }), issuesList(res.data.issues)));
      return;
    }
    const s = res.data.simulation;
    const rule = s.ruleName ? 'Règle appliquée : ' + s.ruleName + (s.templateName ? ' — modèle « ' + s.templateName + ' »' : '') : 'Aucune règle : adresse absente de l\'annuaire.';
    result.replaceChildren(
      h('div', { class: 'card verdict ' + s.kind },
        h('div', { class: 'row' }, h('span', { class: 'pill ' + s.kind, text: s.verdict }), h('span', { class: 'muted small-text', text: rule })),
        h('p', { class: 'verdict-text', text: s.explanation })),
      h('div', { class: 'grid-2' },
        h('div', { class: 'card stack' }, h('h2', { text: 'Ce que l\'expéditeur envoie' }), mailView(s.before, 'Message envoyé')),
        h('div', { class: 'card stack' }, h('h2', { text: 'Ce que reçoit le destinataire' }), mailView(s.after, 'Message reçu'))),
      h('details', { class: 'card' }, h('summary', { text: 'Ce que la passerelle a modifié' }),
        h('ul', { class: 'change-list' }, s.changes.map((c) => h('li', { text: c })))),
      h('details', { class: 'card' }, h('summary', { text: 'Message reçu, au format brut (pour les techniciens)' }),
        h('pre', { class: 'preview-text raw-message', text: s.after.raw })));
  };
  const runSoon = debounce(run, 500);
  [sender, format, sendDate].forEach((el) => el.addEventListener('change', run));
  scenarioList.addEventListener('change', run);
  [subject, message].forEach((el) => el.addEventListener('input', runSoon));

  main.replaceChildren(
    h('div', { class: 'page-head' }, h('div', {},
      h('h1', { text: 'Tester la passerelle' }),
      h('p', { class: 'muted', text: 'Écrivez un message comme le ferait un utilisateur : la console le fait passer par le moteur réel de la passerelle, avec la configuration actuelle (même non publiée), et vous montre ce que recevrait le destinataire. Aucun message n\'est envoyé.' }))),
    h('div', { class: 'card stack' },
      h('div', { class: 'grid-fields' },
        h('div', {}, h('label', { for: 'sim-sender', text: 'Expéditeur' }), sender),
        h('div', {}, h('label', { for: 'sim-format', text: 'Format du message' }), format),
        h('div', {}, h('label', { for: 'sim-subject', text: 'Objet' }), subject),
        h('div', {}, h('label', { for: 'sim-date', text: 'Date d\'envoi' }), sendDate)),
      h('div', {}, h('span', { class: 'field-label', text: 'Situation' }), scenarioList),
      h('div', {}, h('label', { for: 'sim-message', text: 'Texte écrit par l\'utilisateur' }), message),
      h('p', { class: 'muted small-text', text: 'La vraie passerelle ajoute en plus le sceau DKIM et vérifie le code secret de la messagerie : ces deux contrôles dépendent du serveur de messagerie et ne sont pas simulés ici.' })),
    result);
  await run();
}

// ---------- vue : modèles ----------

async function renderTemplates(main, id) {
  if (id) {
    await renderTemplateEditor(main, id);
    return;
  }

  const list = h('div', { class: 'stack' });
  for (const t of state.templates) {
    list.append(h('div', { class: 'card row', style: 'justify-content:space-between' },
      h('div', {}, h('strong', { text: t.name }), h('div', { class: 'muted', text: t.blocks + ' blocs' + (t.errors ? ' · ' + t.errors + ' erreur(s) à corriger' : '') })),
      h('div', { class: 'row' },
        h('button', { type: 'button', onclick: () => { location.hash = '#/templates/' + encodeURIComponent(t.id); }, text: 'Modifier' }),
        h('button', { type: 'button', onclick: () => createTemplate(t.id, 'Copie de ' + t.name), text: 'Dupliquer' }))));
  }

  main.replaceChildren(
    h('div', { class: 'page-head' },
      h('div', {}, h('h1', { text: 'Modèles de signature' }), h('p', { class: 'muted', text: 'Un modèle décrit la mise en page ; les informations de chaque personne viennent de l\'annuaire.' })),
      h('button', { type: 'button', class: 'primary', onclick: () => createTemplate(null, 'Nouveau modèle'), text: 'Nouveau modèle' })),
    state.templates.length ? list : h('p', { class: 'empty', text: 'Aucun modèle.' }));
}

async function createTemplate(copyFrom, name) {
  const res = await api('POST', '/api/templates', { name, copyFrom });
  if (res.ok) {
    toast('Modèle créé.');
    location.hash = '#/templates/' + encodeURIComponent(res.data.id);
  } else {
    toast('Création impossible.', true);
  }
}

function newBlock(type) {
  switch (type) {
    case 'text': return { type, text: 'Votre texte', bold: false, italic: false };
    case 'field': return { type, label: 'Tél. :', value: '{{telephone}}', link: 'Phone' };
    case 'image': return { type, source: 'https://', altText: 'Logo', widthPx: 120, heightPx: 40 };
    case 'separator': return { type, thicknessPx: 1 };
    case 'spacer': return { type, heightPx: 8 };
    case 'links': return { type, items: [{ label: 'Notre site', url: 'https://' }] };
    case 'disclaimer': return { type, text: 'Ce message est confidentiel.', fontSizePx: 10, color: '#777777' };
    default: return null;
  }
}

async function renderTemplateEditor(main, id) {
  const res = await api('GET', '/api/templates/' + encodeURIComponent(id));
  if (!res.ok) {
    main.replaceChildren(h('p', { class: 'empty', text: 'Modèle introuvable.' }));
    return;
  }

  const template = res.data;
  template.style = template.style || {};
  template.blocks = template.blocks || [];
  const users = state.directory.filter((p) => p.kind === 'User' || p.kind === 'SharedMailbox');
  let previewPerson = users.length ? users[0].id : null;

  const previewBox = h('div', { class: 'stack' });
  const issuesBox = h('div');
  const blocksBox = h('div', { class: 'stack' });

  const refreshPreview = debounce(async () => {
    const r = await api('POST', '/api/preview', { template, personId: previewPerson });
    if (!r.data) return;
    if (!r.data.ok) {
      previewBox.replaceChildren(h('p', { class: 'muted', text: 'Aperçu indisponible tant que les erreurs ne sont pas corrigées.' }));
    } else {
      previewBox.replaceChildren(previewFrame(r.data.html), h('h3', { text: 'Version texte' }), h('pre', { class: 'preview-text', text: r.data.text }));
    }
    issuesBox.replaceChildren(issuesList([...(r.data.issues || []), ...(r.data.warnings || [])]));
  }, 350);

  const changed = () => refreshPreview();

  function textInput(obj, key, { multiline = false, placeholder = '' } = {}) {
    const input = h(multiline ? 'textarea' : 'input', { type: multiline ? undefined : 'text', value: obj[key] ?? '', placeholder });
    input.addEventListener('input', () => { obj[key] = input.value; changed(); });
    input.addEventListener('focus', () => { state.lastInput = { input, obj, key }; });
    return input;
  }

  function numberInput(obj, key, min, max, optional = false) {
    const input = h('input', { type: 'number', min, max, value: obj[key] ?? '' });
    input.addEventListener('input', () => {
      obj[key] = input.value === '' && optional ? null : Number(input.value);
      changed();
    });
    return input;
  }

  function colorInput(obj, key, fallback) {
    const input = h('input', { type: 'color', value: (obj[key] || fallback || '#333333').toLowerCase() });
    input.addEventListener('input', () => { obj[key] = input.value.toUpperCase(); changed(); });
    return input;
  }

  function checkbox(obj, key, labelText) {
    const input = h('input', { type: 'checkbox', checked: Boolean(obj[key]) });
    input.addEventListener('change', () => { obj[key] = input.checked; changed(); });
    return h('label', { class: 'check' }, input, labelText);
  }

  function select(obj, key, options) {
    const el = h('select', {}, Object.entries(options).map(([value, text]) => h('option', { value, text })));
    el.value = obj[key] ?? Object.keys(options)[0];
    el.addEventListener('change', () => { obj[key] = el.value; changed(); });
    return el;
  }

  function field(labelText, control) {
    return h('div', {}, h('label', { text: labelText }), control);
  }

  function blockEditor(block) {
    switch (block.type) {
      case 'text': {
        const custom = { on: Boolean(block.color) };
        const colorBox = h('div', { class: 'row' });
        const toggle = h('input', { type: 'checkbox', checked: custom.on });
        const drawColor = () => colorBox.replaceChildren(h('label', { class: 'check' }, toggle, 'Couleur personnalisée'), custom.on ? colorInput(block, 'color', template.style.textColor) : '');
        toggle.addEventListener('change', () => { custom.on = toggle.checked; block.color = custom.on ? (template.style.textColor || '#333333') : null; drawColor(); changed(); });
        drawColor();
        return [field('Texte', textInput(block, 'text', { multiline: true })),
          h('div', { class: 'row' }, checkbox(block, 'bold', 'Gras'), checkbox(block, 'italic', 'Italique'), checkbox(block, 'useAccentColor', 'Couleur d\'accent')),
          h('div', { class: 'grid-fields' }, field('Taille (px, facultatif)', numberInput(block, 'fontSizePx', 8, 32, true)), colorBox)];
      }
      case 'field':
        return [h('div', { class: 'grid-fields' }, field('Libellé', textInput(block, 'label')), field('Valeur', textInput(block, 'value')), field('Lien', select(block, 'link', LINK_KINDS))),
          h('p', { class: 'muted', text: 'La ligne disparaît automatiquement si la valeur est vide pour une personne.' })];
      case 'image': {
        const fromPc = /^asset:/.test(block.source || '');
        const picker = imagePicker((img) => {
          block.source = img.source;
          Object.assign(block, fitImage(img.width, img.height));
          drawBlocks();
          changed();
        }, fromPc ? 'Changer d\'image…' : 'Choisir une image sur le PC…');
        const sourceRow = fromPc
          ? h('div', { class: 'row' }, h('img', { class: 'thumb', src: '/api/assets/' + block.source.slice('asset:'.length), alt: '' }),
            h('span', { class: 'muted', text: 'Image choisie sur le PC (PNG, JPG ou GIF).' }), picker,
            h('button', { type: 'button', class: 'small', onclick: () => { block.source = 'https://'; drawBlocks(); changed(); }, text: 'Utiliser une adresse https' }))
          : h('div', { class: 'stack' }, h('div', { class: 'row' }, picker, h('span', { class: 'muted', text: 'ou indiquez l\'adresse d\'une image déjà en ligne :' })),
            textInput(block, 'source', { placeholder: 'https://www.votre-site.fr/logo.png' }));
        return [field('Image', sourceRow),
          field('Texte alternatif (obligatoire)', textInput(block, 'altText')),
          h('div', { class: 'grid-fields' }, field('Largeur (px)', numberInput(block, 'widthPx', 1, 600)), field('Hauteur (px)', numberInput(block, 'heightPx', 1, 400)), field('Lien (facultatif)', textInput(block, 'linkUrl', { placeholder: 'https://' })))];
      }
      case 'separator':
        return [h('div', { class: 'grid-fields' }, field('Épaisseur (px)', numberInput(block, 'thicknessPx', 1, 4)), field('Couleur', colorInput(block, 'color', template.style.accentColor)))];
      case 'spacer':
        return [field('Hauteur (px)', numberInput(block, 'heightPx', 1, 40))];
      case 'links': {
        const box = h('div', { class: 'stack' });
        const draw = () => {
          box.replaceChildren(...block.items.map((item, i) => h('div', { class: 'row' },
            h('div', { style: 'flex:1' }, textInput(item, 'label', { placeholder: 'Libellé' })),
            h('div', { style: 'flex:2' }, textInput(item, 'url', { placeholder: 'https://' })),
            h('button', { type: 'button', class: 'small danger', 'aria-label': 'Retirer ce lien', onclick: () => { block.items.splice(i, 1); draw(); changed(); }, text: '✕' }))),
          h('button', { type: 'button', class: 'small', onclick: () => { block.items.push({ label: '', url: 'https://' }); draw(); changed(); }, text: '+ Ajouter un lien' }));
        };
        draw();
        return [box];
      }
      case 'disclaimer':
        return [field('Texte', textInput(block, 'text', { multiline: true })),
          h('div', { class: 'grid-fields' }, field('Taille (px)', numberInput(block, 'fontSizePx', 8, 14)), field('Couleur', colorInput(block, 'color', '#777777')))];
      default:
        return [h('p', { class: 'muted', text: 'Ce type de bloc n\'est pas encore modifiable dans la console (il est conservé tel quel).' })];
    }
  }

  function drawBlocks() {
    blocksBox.replaceChildren(...template.blocks.map((block, index) => h('div', { class: 'block-card' },
      h('div', { class: 'block-head' },
        h('span', { class: 'block-type', text: (index + 1) + '. ' + (BLOCK_TYPES[block.type] || block.type) + ((block.conditions && block.conditions.length) ? ' (affichage conditionnel)' : '') }),
        h('div', { class: 'row' },
          h('button', { type: 'button', class: 'small', 'aria-label': 'Monter', disabled: index === 0, onclick: () => { move(index, -1); }, text: '↑' }),
          h('button', { type: 'button', class: 'small', 'aria-label': 'Descendre', disabled: index === template.blocks.length - 1, onclick: () => { move(index, 1); }, text: '↓' }),
          h('button', { type: 'button', class: 'small danger', 'aria-label': 'Supprimer le bloc', onclick: () => { template.blocks.splice(index, 1); drawBlocks(); changed(); }, text: '✕' }))),
      ...blockEditor(block))));
  }

  function move(index, delta) {
    const [block] = template.blocks.splice(index, 1);
    template.blocks.splice(index + delta, 0, block);
    drawBlocks();
    changed();
  }

  const addSelect = h('select', {}, h('option', { value: '', text: 'Ajouter un bloc…' }),
    Object.entries(BLOCK_TYPES).filter(([t]) => t !== 'columns').map(([value, text]) => h('option', { value, text })));
  addSelect.addEventListener('change', () => {
    const block = newBlock(addSelect.value);
    if (block) { template.blocks.push(block); drawBlocks(); changed(); }
    addSelect.value = '';
  });

  const chips = h('div', { class: 'chips' }, FIELDS.map(([key, label]) => h('button', {
    type: 'button', class: 'chip', title: 'Insérer {{' + key + '}}', text: label,
    onclick: () => {
      const target = state.lastInput;
      if (!target) { toast('Cliquez d\'abord dans un champ de texte.'); return; }
      const token = '{{' + key + '}}';
      const { input } = target;
      const start = input.selectionStart ?? input.value.length;
      input.value = input.value.slice(0, start) + token + input.value.slice(input.selectionEnd ?? start);
      target.obj[target.key] = input.value;
      input.focus();
      changed();
    },
  })));

  const personSelect = h('select', {}, users.map((p) => h('option', { value: p.id, text: personName(p) })));
  if (previewPerson) personSelect.value = previewPerson;
  personSelect.addEventListener('change', () => { previewPerson = personSelect.value; changed(); });

  const nameInput = h('input', { type: 'text', value: template.name });
  nameInput.addEventListener('input', () => { template.name = nameInput.value; });
  const fontSelect = h('select', {}, FONTS.map((f) => h('option', { value: f, text: f.split(',')[0] })));
  fontSelect.value = template.style.fontFamily || FONTS[0];
  fontSelect.addEventListener('change', () => { template.style.fontFamily = fontSelect.value; changed(); });

  async function save() {
    const r = await api('PUT', '/api/templates/' + encodeURIComponent(template.id), template);
    if (!r.ok) { toast('Enregistrement impossible.', true); return; }
    const errors = (r.data.issues || []).filter((i) => i.severity === 'Error');
    toast(errors.length ? 'Enregistré, mais ' + errors.length + ' erreur(s) empêcheront la publication.' : 'Modèle enregistré.', errors.length > 0);
    await refreshStatus();
  }

  async function remove() {
    if (!confirm('Supprimer définitivement le modèle « ' + template.name + ' » ?')) return;
    const r = await api('DELETE', '/api/templates/' + encodeURIComponent(template.id));
    if (r.ok) { toast('Modèle supprimé.'); location.hash = '#/templates'; } else { toast((r.data && r.data.message) || 'Suppression impossible.', true); }
  }

  // ----- mode expert (HTML) -----
  const styleGrid = h('div', { class: 'grid-fields' },
    field('Police', fontSelect),
    field('Taille (px)', numberInput(template.style, 'fontSizePx', 8, 24)),
    field('Texte', colorInput(template.style, 'textColor', '#333333')),
    field('Accent', colorInput(template.style, 'accentColor', '#0B5394')),
    field('Liens', colorInput(template.style, 'linkColor', '#0B5394')));
  const htmlInput = textInput(template, 'customHtml', { multiline: true });
  htmlInput.classList.add('code-input');
  htmlInput.id = 'expert-html';
  htmlInput.rows = 18;
  htmlInput.spellcheck = false;
  const textVersion = textInput(template, 'customText', { multiline: true, placeholder: 'Facultatif : sinon déduite du HTML.' });
  textVersion.id = 'expert-text';
  textVersion.rows = 5;
  const expertPane = h('div', { class: 'card stack' },
    h('h3', { text: 'HTML de la signature (mode expert)' }),
    h('p', { class: 'muted small-text', text: 'Les informations s\'écrivent {{displayName}}, {{jobTitle|Collaborateur}}… Le HTML est nettoyé avant envoi : scripts, formulaires, cadres et feuilles de style sont retirés (signalé dans « Vérifications », avec ce qu\'Outlook ou Gmail affichent mal). Préférez des tableaux et des styles en ligne.' }),
    h('div', {}, h('label', { for: 'expert-html', text: 'Code HTML' }), htmlInput),
    h('div', {}, h('label', { for: 'expert-text', text: 'Version texte' }), textVersion),
    h('div', { class: 'row' },
      imagePicker((img) => {
        const size = fitImage(img.width, img.height);
        const tag = '<img src="' + img.source + '" alt="Logo" width="' + size.widthPx + '" height="' + size.heightPx + '" style="display:block;border:0">';
        const start = htmlInput.selectionStart ?? htmlInput.value.length;
        htmlInput.value = htmlInput.value.slice(0, start) + tag + htmlInput.value.slice(htmlInput.selectionEnd ?? start);
        template.customHtml = htmlInput.value;
        changed();
      }, 'Insérer une image du PC…'),
      h('button', { type: 'button', onclick: () => startFromBlocks(true), text: 'Repartir des blocs' }),
      h('button', { type: 'button', onclick: () => setMode(false), text: 'Revenir à l\'éditeur simple' })));
  const simpleButton = h('button', { type: 'button', class: 'tab', onclick: () => setMode(false), text: 'Éditeur simple (blocs)' });
  const expertButton = h('button', { type: 'button', class: 'tab', onclick: () => setMode(true), text: 'Expert (HTML)' });
  const modeBar = h('div', { class: 'tabs', role: 'tablist' }, simpleButton, expertButton);

  // Une ligne par élément de tableau : lisible, sans changer le rendu (espaces entre cellules non affichés).
  function formatHtml(html) {
    return html
      .replace(/(<(?:table|tr|td)\b[^>]*>|<\/table>)/g, '\n$1')
      .replace(/(<\/tr>)/g, '$1\n')
      .replace(/\n{2,}/g, '\n')
      .trim();
  }

  async function startFromBlocks(replace) {
    if (!replace && template.customHtml) return;
    const r = await api('POST', '/api/templates/expert-start', { ...template, customHtml: null, customText: null });
    if (!r.ok) { toast((r.data && r.data.message) || 'Impossible de partir des blocs.', true); template.customHtml = template.customHtml || '<p>{{displayName}}</p>'; }
    else { template.customHtml = formatHtml(r.data.html); }
    htmlInput.value = template.customHtml;
    changed();
  }

  function setMode(expert) {
    for (const el of [styleGrid, blocksBox, addSelect]) el.hidden = expert;
    expertPane.hidden = !expert;
    simpleButton.setAttribute('aria-selected', String(!expert));
    expertButton.setAttribute('aria-selected', String(expert));
    if (expert) {
      startFromBlocks(false);
    } else if (template.customHtml) {
      template.customHtml = null;
      template.customText = null;
      htmlInput.value = '';
      textVersion.value = '';
      toast('Éditeur simple : le HTML expert sera abandonné à l\'enregistrement.');
      changed();
    }
  }

  drawBlocks();
  main.replaceChildren(
    h('div', { class: 'page-head' },
      h('div', {}, h('a', { href: '#/templates', text: '← Tous les modèles' }), h('h1', { text: 'Modifier le modèle' })),
      h('div', { class: 'row' },
        h('button', { type: 'button', class: 'danger', onclick: remove, text: 'Supprimer' }),
        h('button', { type: 'button', class: 'primary', onclick: save, text: 'Enregistrer' }))),
    h('div', { class: 'grid-2' },
      h('div', { class: 'stack' },
        modeBar,
        h('div', { class: 'card stack' },
          field('Nom du modèle', nameInput),
          styleGrid),
        h('div', { class: 'card stack' },
          h('h3', { text: 'Informations de la personne' }),
          h('p', { class: 'muted', text: 'Cliquez dans un champ de texte, puis sur une information pour l\'insérer. Ajoutez « |texte » pour une valeur de repli, par exemple {{jobTitle|Collaborateur}}.' }),
          chips),
        blocksBox,
        addSelect,
        expertPane),
      h('div', { class: 'stack', style: 'position:sticky;top:76px' },
        h('div', { class: 'card stack' }, h('div', { class: 'row', style: 'justify-content:space-between' }, h('h2', { text: 'Aperçu' }), h('div', { style: 'min-width:200px' }, personSelect)), previewBox),
        h('div', { class: 'card' }, h('h3', { text: 'Vérifications' }), issuesBox))));
  const expertAtStart = Boolean(template.customHtml && template.customHtml.trim());
  for (const el of [styleGrid, blocksBox, addSelect]) el.hidden = expertAtStart;
  expertPane.hidden = !expertAtStart;
  simpleButton.setAttribute('aria-selected', String(!expertAtStart));
  expertButton.setAttribute('aria-selected', String(expertAtStart));
  changed();
}

// ---------- vue : règles ----------

async function renderRules(main) {
  const rules = state.rules.map((r) => ({ ...r, target: { ...r.target }, exclusions: r.exclusions || [] }));
  const groups = groupsFromDirectory();
  const people = state.directory;
  const templates = state.templates;
  const issuesBox = h('div');
  const tbody = h('tbody');

  function targetControls(rule) {
    const kind = h('select', {}, h('option', { value: 'All', text: 'Tous les utilisateurs' }), h('option', { value: 'Group', text: 'Un groupe' }), h('option', { value: 'User', text: 'Une personne / adresse' }));
    kind.value = rule.target.kind;
    const valueBox = h('div');
    const drawValue = () => {
      if (rule.target.kind === 'All') { valueBox.replaceChildren(); return; }
      const options = rule.target.kind === 'Group'
        ? groups.map((g) => h('option', { value: g, text: g }))
        : people.map((p) => h('option', { value: p.email, text: personName(p) + ' (' + p.email + ')' }));
      const sel = h('select', {}, h('option', { value: '', text: 'Choisir…' }), options);
      sel.value = rule.target.value || '';
      sel.addEventListener('change', () => { rule.target.value = sel.value; });
      valueBox.replaceChildren(sel);
    };
    kind.addEventListener('change', () => { rule.target.kind = kind.value; rule.target.value = null; drawValue(); });
    drawValue();
    return h('div', { class: 'stack' }, kind, valueBox);
  }

  function draw() {
    rules.sort((a, b) => a.priority - b.priority);
    tbody.replaceChildren(...rules.map((rule, index) => {
      const priority = h('input', { type: 'number', min: 1, value: rule.priority, style: 'width:80px', 'aria-label': 'Priorité' });
      priority.addEventListener('change', () => { rule.priority = Number(priority.value); });
      const name = h('input', { type: 'text', value: rule.name, 'aria-label': 'Nom de la règle' });
      name.addEventListener('input', () => { rule.name = name.value; });
      const action = h('select', { 'aria-label': 'Signature' }, templates.map((t) => h('option', { value: 't:' + t.id, text: t.name })), h('option', { value: 'none', text: '— Aucune signature —' }));
      action.value = rule.action === 'NoSignature' ? 'none' : 't:' + rule.templateId;
      action.addEventListener('change', () => {
        if (action.value === 'none') { rule.action = 'NoSignature'; rule.templateId = null; } else { rule.action = 'ApplyTemplate'; rule.templateId = action.value.slice(2); }
      });
      const lock = h('select', { 'aria-label': 'Verrouillage' }, h('option', { value: 'Enforced', text: 'Imposée' }), h('option', { value: 'FillOnly', text: 'Remplie seulement' }));
      lock.value = rule.lock || 'Enforced';
      lock.addEventListener('change', () => { rule.lock = lock.value; });
      const from = h('input', { type: 'date', value: rule.validFrom || '', 'aria-label': 'Début de la période' });
      const until = h('input', { type: 'date', value: rule.validUntil || '', 'aria-label': 'Fin de la période' });
      from.addEventListener('change', () => { rule.validFrom = from.value || null; });
      until.addEventListener('change', () => { rule.validUntil = until.value || null; });
      const period = h('div', { class: 'period' }, h('span', { class: 'muted small-text', text: 'du' }), from, h('span', { class: 'muted small-text', text: 'au' }), until);
      const enabled = h('input', { type: 'checkbox', checked: rule.enabled !== false, 'aria-label': 'Règle active' });
      enabled.addEventListener('change', () => { rule.enabled = enabled.checked; });
      return h('tr', {},
        h('td', {}, priority),
        h('td', {}, name, rule.exclusions.length ? h('div', { class: 'muted', text: rule.exclusions.length + ' exclusion(s)' }) : ''),
        h('td', {}, targetControls(rule)),
        h('td', {}, action),
        h('td', {}, period),
        h('td', {}, lock),
        h('td', {}, enabled),
        h('td', {}, h('button', { type: 'button', class: 'small danger', 'aria-label': 'Supprimer la règle', onclick: () => { rules.splice(index, 1); draw(); }, text: '✕' })));
    }));
  }

  function add() {
    const used = new Set(rules.map((r) => r.priority));
    let priority = 10;
    while (used.has(priority)) priority += 10;
    rules.push({ id: '', name: 'Nouvelle règle', priority, enabled: true, target: { kind: 'Group', value: groups[0] || null }, exclusions: [], action: 'ApplyTemplate', templateId: templates[0] && templates[0].id, lock: 'Enforced' });
    draw();
  }

  async function save() {
    const r = await api('PUT', '/api/rules', rules);
    if (!r.ok) { toast('Enregistrement impossible.', true); return; }
    state.rules = r.data.rules;
    issuesBox.replaceChildren(issuesList(r.data.issues));
    const errors = (r.data.issues || []).filter((i) => i.severity === 'Error');
    toast(errors.length ? 'Règles enregistrées, mais ' + errors.length + ' erreur(s) empêcheront la publication.' : 'Règles enregistrées.', errors.length > 0);
    await refreshStatus();
  }

  const initial = await api('GET', '/api/rules');
  issuesBox.replaceChildren(issuesList(initial.data && initial.data.issues));
  draw();
  main.replaceChildren(
    h('div', { class: 'page-head' },
      h('div', {}, h('h1', { text: 'Règles' }),
        h('p', { class: 'muted', text: 'Chaque personne reçoit la signature de la première règle qui la concerne, dans l\'ordre des priorités (1 = la plus prioritaire). La règle « Tous les utilisateurs » sert de règle par défaut : gardez-la en dernier.' }),
        h('p', { class: 'muted', text: 'Signature temporaire (salon, congés, campagne…) : indiquez une période ; la règle ne s\'applique que ces jours-là (dates incluses) et la signature habituelle revient ensuite toute seule, sans republier.' })),
      h('div', { class: 'row' }, h('button', { type: 'button', onclick: add, text: '+ Ajouter une règle' }), h('button', { type: 'button', class: 'primary', onclick: save, text: 'Enregistrer les règles' }))),
    h('div', { class: 'table-wrap' }, h('table', {},
      h('thead', {}, h('tr', {}, ['Priorité', 'Nom', 'Pour qui', 'Signature', 'Période (facultatif)', 'Verrouillage', 'Active', ''].map((t) => h('th', { text: t })))),
      tbody)),
    h('div', { class: 'card', style: 'margin-top:16px' }, h('h3', { text: 'Vérifications' }), issuesBox));
}

// ---------- vue : annuaire ----------

function downloadCsvTemplate() {
  const lines = [
    'Adresse e-mail;Prénom;Nom;Fonction;Service;Société;Téléphone;Mobile;Groupes',
    'marie.durand@exemple.fr;Marie;Durand;Comptable;Finance;Exemple SA;+33 1 00 00 00 01;;Finance|Siège',
  ];
  const blob = new Blob(['﻿' + lines.join('\r\n') + '\r\n'], { type: 'text/csv;charset=utf-8' });
  const link = h('a', { href: URL.createObjectURL(blob), download: 'modele-annuaire.csv' });
  document.body.append(link);
  link.click();
  link.remove();
}

async function renderDirectory(main) {
  const result = h('div');
  const fileInput = h('input', { type: 'file', accept: '.csv,text/csv', 'aria-label': 'Fichier CSV de l\'annuaire' });
  fileInput.addEventListener('change', async () => {
    const file = fileInput.files && fileInput.files[0];
    if (!file) return;
    if (!confirm('L\'import remplace tout l\'annuaire actuel par le contenu du fichier « ' + file.name + ' ». Continuer ?')) { fileInput.value = ''; return; }
    const r = await api('POST', '/api/directory/import', await file.arrayBuffer(), true);
    const data = r.data || {};
    const errors = (data.errors || []).map((e) => ({ severity: 'Warning', location: 'Ligne ' + e.line, message: e.message }));
    if (r.ok) {
      toast(data.imported + ' personne(s) importée(s).');
      await refreshStatus();
      await navigate();
      document.getElementById('view').prepend(h('div', { class: 'card', style: 'margin-bottom:16px' }, h('h3', { text: 'Résultat de l\'import : ' + data.imported + ' personne(s)' }), errors.length ? issuesList(errors) : h('div', { class: 'ok-box', text: 'Toutes les lignes ont été importées.' })));
    } else {
      result.replaceChildren(h('h3', { text: 'Import refusé' }), issuesList(errors.length ? errors : [{ severity: 'Error', message: 'Fichier illisible.' }]));
    }
    fileInput.value = '';
  });

  const tbody = h('tbody', {}, state.directory.map((p) => h('tr', {},
    h('td', {}, h('strong', { text: personName(p) })),
    h('td', { text: p.email }),
    h('td', { text: (p.fields && p.fields.jobTitle) || '—' }),
    h('td', { text: (p.fields && p.fields.department) || '—' }),
    h('td', { text: (p.groups || []).join(', ') || '—' }),
    h('td', { text: p.kind === 'SharedMailbox' ? 'Boîte partagée' : p.kind === 'Service' ? 'Compte technique' : 'Utilisateur' }))));

  main.replaceChildren(
    h('div', { class: 'page-head' },
      h('div', {}, h('h1', { text: 'Annuaire' }), h('p', { class: 'muted', text: 'Les informations des signatures viennent de l\'annuaire. Dans cette version, il se charge depuis un fichier CSV (export Excel accepté).' })),
      h('div', { class: 'row' }, h('button', { type: 'button', onclick: downloadCsvTemplate, text: 'Télécharger un fichier exemple' }))),
    h('div', { class: 'card stack', style: 'margin-bottom:16px' }, h('label', { text: 'Importer un fichier CSV' }), fileInput, result),
    state.directory.length
      ? h('div', { class: 'table-wrap' }, h('table', {}, h('thead', {}, h('tr', {}, ['Nom', 'Adresse', 'Fonction', 'Service', 'Groupes', 'Type'].map((t) => h('th', { text: t })))), tbody))
      : h('p', { class: 'empty', text: 'Annuaire vide.' }));
}

// ---------- vue : postes (agent Outlook) ----------

const ACCOUNT_STATES = {
  Installed: { label: 'Signature installée', kind: 'ok' },
  NoSignature: { label: 'Aucune signature (règle)', kind: 'neutral' },
  Unknown: { label: 'Inconnu de l\'annuaire', kind: 'warning' },
  Error: { label: 'Erreur', kind: 'warning' },
};

function since(iso) {
  const seconds = Math.max(0, Math.round((Date.now() - new Date(iso).getTime()) / 1000));
  if (seconds < 60) return 'il y a ' + seconds + ' s';
  if (seconds < 3600) return 'il y a ' + Math.round(seconds / 60) + ' min';
  if (seconds < 86400) return 'il y a ' + Math.round(seconds / 3600) + ' h';
  return new Date(iso).toLocaleString('fr-FR');
}

// « Essayer dans votre Outlook » : parcours guidé en 3 étapes (agent détecté, signature choisie, Outlook rouvert).
const trialForm = { mode: null, name: '', title: '', company: '', phone: '', person: '', busy: false, submittedAt: 0, account: null };

function knownAddress(address) {
  const a = (address || '').toLowerCase();
  return state.directory.some((p) => p.email.toLowerCase() === a || (p.aliases || []).some((x) => x.toLowerCase() === a));
}

function trialCard(data, redraw) {
  const { latestVersion, agents, mappings } = data;
  const settings = data.settings || { hideOtherSignatures: false };
  const people = state.directory.filter((p) => p.enabled !== false && (p.kind || 'User') === 'User');
  const agent = agents.slice().sort((a, b) => new Date(b.lastSeenUtc) - new Date(a.lastSeenUtc))[0];
  const connected = Boolean(agent) && (Date.now() - new Date(agent.lastSeenUtc).getTime()) < 150000;
  const account = agent && agent.accounts.length ? agent.accounts[0] : null;
  const status = agent && account ? (agent.statuses || []).find((s) => s.account === account) : null;
  const installed = Boolean(agent) && latestVersion > 0 && agent.appliedVersion === latestVersion && Boolean(status) && status.status === 'Installed';
  const pending = !installed && trialForm.submittedAt > 0 && Date.now() - trialForm.submittedAt < 180000;

  // Valeurs proposées : la fiche existante de cette adresse, ou la personne déjà associée.
  if (account && trialForm.account !== account) {
    trialForm.account = account;
    const mine = state.directory.find((p) => p.email.toLowerCase() === account.toLowerCase());
    const mapped = mappings[account] || mappings[account.toLowerCase()];
    trialForm.mode = mapped ? 'example' : 'me';
    trialForm.person = mapped || (people[0] && people[0].email) || '';
    if (mine && mine.fields) {
      trialForm.name = mine.fields.displayName || '';
      trialForm.title = mine.fields.jobTitle || '';
      trialForm.company = mine.fields.company || '';
      trialForm.phone = mine.fields.telephone || '';
    }
  }

  const step = (n, title, done, current, ...content) => h('li', { class: 'trial-step' + (done ? ' done' : '') + (current ? ' current' : '') },
    h('div', { class: 'trial-num', text: done ? '✓' : String(n) }),
    h('div', { class: 'stack trial-body' }, h('h3', { text: title }), ...content));

  const input = (key, label, placeholder, required) => {
    const el = h('input', { type: 'text', value: trialForm[key], placeholder, id: 'trial-' + key, required: required || undefined });
    el.addEventListener('input', () => { trialForm[key] = el.value; });
    return h('div', {}, h('label', { for: 'trial-' + key, text: label }), el);
  };

  async function install() {
    if (trialForm.mode === 'me' && !trialForm.name.trim()) { toast('Indiquez votre nom et prénom.', true); return; }
    trialForm.busy = true;
    redraw(true);
    const others = agent.accounts.filter((a) => a !== account);
    let r;
    if (trialForm.mode === 'me') {
      r = await api('POST', '/api/directory/person', { email: account, displayName: trialForm.name, jobTitle: trialForm.title, company: trialForm.company, telephone: trialForm.phone });
      for (const other of others.filter((a) => !knownAddress(a))) {
        if (r.ok) r = await api('PUT', '/api/agents/mappings', { account: other, address: account });
      }
    } else {
      r = { ok: true };
      for (const a of agent.accounts) {
        if (r.ok) r = await api('PUT', '/api/agents/mappings', { account: a, address: trialForm.person });
      }
    }
    if (r.ok) r = await api('POST', '/api/publish');
    trialForm.busy = false;
    if (!r.ok) {
      const issues = (r.data && r.data.issues) || [];
      toast(((r.data && r.data.message) || 'Installation impossible.') + (issues.length ? ' ' + issues[0].message : ''), true);
      redraw(true);
      return;
    }
    trialForm.submittedAt = Date.now();
    await loadAll();
    await refreshStatus();
    toast('C\'est parti : la signature arrive dans votre Outlook dans une dizaine de secondes.');
    redraw(true);
  }

  let chooser;
  if (!connected) {
    chooser = [];
  } else if (!agent.officeVersion) {
    chooser = [h('p', { class: 'warning-box', text: 'Outlook classique est introuvable sur ce PC : l\'agent ne peut rien installer. (Le nouvel Outlook et Outlook sur le web ne sont pas encore pris en charge.)' })];
  } else if (!account) {
    chooser = [h('p', { class: 'warning-box', text: 'Aucun compte de messagerie trouvé dans Outlook. Ouvrez Outlook une fois avec votre compte, puis fermez et relancez l\'agent.' })];
  } else {
    const modeChoice = (value, label) => {
      const radio = h('input', { type: 'radio', name: 'trial-mode', value, checked: trialForm.mode === value });
      radio.addEventListener('change', () => { trialForm.mode = value; redraw(true); });
      return h('label', { class: 'check' }, radio, label);
    };
    const select = h('select', { 'aria-label': 'Personne de l\'exemple' }, people.map((p) => h('option', { value: p.email, text: personName(p) })));
    select.value = trialForm.person;
    select.addEventListener('change', () => { trialForm.person = select.value; });
    chooser = [
      h('p', {}, 'Adresse trouvée dans votre Outlook : ', h('strong', { text: account }), ' — vous n\'avez rien à taper.'),
      h('div', { class: 'row' }, modeChoice('me', 'Avec mon nom'), modeChoice('example', 'Avec la signature d\'une personne de l\'exemple')),
      trialForm.mode === 'me'
        ? h('div', { class: 'grid-fields' }, input('name', 'Nom et prénom', 'Marie Durand', true), input('title', 'Fonction (facultatif)', 'Directrice commerciale'),
          input('company', 'Société (facultatif)', 'Ma Société'), input('phone', 'Téléphone (facultatif)', '06 12 34 56 78'))
        : h('div', {}, h('label', { text: 'Personne' }), select),
      h('div', { class: 'row' },
        h('button', { type: 'button', class: 'primary', id: 'trial-install', disabled: trialForm.busy || undefined, onclick: install, text: trialForm.busy ? 'Installation…' : 'Installer dans mon Outlook' }),
        h('span', { class: 'muted small-text', text: 'Utilise le modèle « Signature classique » (avec votre logo si vous l\'avez ajouté). Après une modification de modèle, cliquez de nouveau ici.' })),
    ];
  }

  return h('div', { class: 'card stack' },
    h('h2', { text: 'Essayer dans votre Outlook' }),
    h('p', { class: 'muted', text: 'Trois étapes ; cette page se met à jour toute seule. Votre signature actuelle n\'est pas effacée.' }),
    h('ol', { class: 'trial-steps' },
      step(1, 'Lancer l\'agent', connected, !connected,
        connected
          ? h('p', { class: 'ok-text', text: 'Agent connecté (' + agent.machine + ').' })
          : h('div', { class: 'stack' },
            h('p', { text: 'Dans le dossier où se trouve SignatureManager.exe, double-cliquez sur SignatureManagerAgent.exe. Si Windows affiche un avertissement : « Informations complémentaires » puis « Exécuter quand même ». Une fenêtre noire s\'ouvre : laissez-la ouverte.' }),
            h('p', { class: 'muted', text: 'En attente de l\'agent…' }))),
      step(2, 'Choisir la signature', installed, connected && !installed && !pending, ...chooser),
      step(3, 'Rouvrir Outlook', false, installed || pending,
        installed
          ? h('div', { class: 'stack' },
            h('p', { class: 'ok-box', text: 'Signature installée dans votre Outlook. Fermez complètement Outlook, rouvrez-le, puis cliquez sur « Nouveau message » : la signature est en bas. Elle est aussi utilisée pour les réponses.' }),
            h('ul', { class: 'steps muted' },
              h('li', { text: 'Essayez de la modifier (Fichier → Options → Courrier → Signatures, « Signature Manager ») : quelques secondes après, elle est remise en place.' }),
              h('li', { text: 'Pour que l\'agent démarre tout seul avec Windows, sans fenêtre noire : double-cliquez sur « Installer l\'agent » dans le dossier. Vous pourrez ensuite fermer la fenêtre noire de l\'agent.' }),
              h('li', { text: 'Pour tout retirer : double-cliquez sur « Retirer la signature Outlook » dans le dossier (il arrête l\'agent), puis rouvrez Outlook.' })),
            strictToggle(settings, redraw))
          : pending
            ? h('p', { text: 'Installation en cours : l\'agent récupère la signature (une dizaine de secondes)…' })
            : h('p', { class: 'muted', text: 'Après l\'étape 2.' }))));
}

// Mode strict : l'agent retire de la liste d'Outlook les autres signatures (mises de côté, jamais effacées).
function strictToggle(settings, redraw) {
  const box = h('input', { type: 'checkbox', id: 'strict-mode', checked: Boolean(settings.hideOtherSignatures) });
  box.addEventListener('change', async () => {
    const r = await api('PUT', '/api/agents/settings', { hideOtherSignatures: box.checked });
    toast(!r.ok ? 'Réglage impossible.' : box.checked
      ? 'Mode strict activé : dans quelques secondes, vos autres signatures disparaissent de la liste d\'Outlook et la signature est contrôlée à chaque envoi (rouvrez Outlook).'
      : 'Mode strict désactivé : vos autres signatures reviennent dans Outlook dans quelques secondes (rouvrez Outlook).', !r.ok);
    redraw(true);
  });
  return h('div', { class: 'strict-box stack' },
    h('label', { class: 'check', for: 'strict-mode' }, box, h('strong', { text: 'Mode strict : signature imposée dans Outlook' })),
    h('ul', { class: 'steps muted small-text' },
      h('li', { text: 'On ne peut plus choisir une autre signature : vos autres signatures sont retirées de la liste d\'Outlook. Elles ne sont pas effacées : elles sont mises de côté et reviennent quand vous décochez cette case ou retirez l\'agent.' }),
      h('li', { text: 'Si quelqu\'un efface la signature dans un message (ou la remplace), elle est remise au moment de l\'envoi. Il faut que l\'agent tourne : fenêtre noire ouverte, ou agent installé (« Installer l\'agent »).' })));
}

async function renderAgents(main) {
  const head = h('div', { class: 'page-head' }, h('div', {},
    h('h1', { text: 'Postes (Outlook)' }),
    h('p', { class: 'muted', text: 'L\'agent installe la signature directement dans Outlook classique pour Windows, la choisit pour les nouveaux messages et les réponses, et la remet en place si quelqu\'un la modifie.' })));
  const trial = h('div');
  const body = h('div', { class: 'stack' });
  main.replaceChildren(head, trial, body);

  const draw = async (force = false) => {
    // Pas de rafraîchissement pendant une saisie ou un choix dans une liste.
    const active = document.activeElement;
    if (!force && active && ['SELECT', 'INPUT'].includes(active.tagName) && main.contains(active)) return;
    const res = await api('GET', '/api/agents');
    if (!res.ok) return;
    const { latestVersion, agents, mappings } = res.data;
    const people = state.directory.filter((p) => p.enabled !== false);
    trial.replaceChildren(trialCard(res.data, draw));
    if (!agents.length) {
      body.replaceChildren();
      return;
    }
    body.replaceChildren(h('h2', { text: 'Détail des postes' }), ...agents.map((agent) => {
      const upToDate = latestVersion > 0 && agent.appliedVersion === latestVersion;
      const versionPill = latestVersion === 0
        ? h('span', { class: 'pill warning', text: 'Rien de publié' })
        : h('span', { class: 'pill ' + (upToDate ? 'ok' : 'warning'), text: upToDate ? 'À jour (version ' + latestVersion + ')' : 'Version ' + agent.appliedVersion + ' → ' + latestVersion + ' en attente' });
      const statuses = agent.statuses || [];
      const accounts = agent.accounts.length ? agent.accounts : [];
      const rows = accounts.map((account) => {
        const status = statuses.find((s) => s.account === account);
        const info = status ? (ACCOUNT_STATES[status.status] || { label: status.status, kind: 'neutral' }) : { label: 'En attente du prochain passage', kind: 'neutral' };
        const select = h('select', { 'aria-label': 'Signature à utiliser pour ' + account },
          h('option', { value: '', text: people.some((p) => p.email.toLowerCase() === account.toLowerCase()) ? '— Selon l\'annuaire —' : '— Aucune (compte hors annuaire) —' }),
          people.map((p) => h('option', { value: p.email, text: personName(p) + ' — ' + p.email })));
        select.value = mappings[account] || mappings[account.toLowerCase()] || '';
        select.addEventListener('change', async () => {
          const r = await api('PUT', '/api/agents/mappings', { account, address: select.value || null });
          toast(r.ok ? 'Association enregistrée : appliquée au prochain passage de l\'agent (moins d\'une minute).' : ((r.data && r.data.message) || 'Association impossible.'), !r.ok);
        });
        return h('tr', {},
          h('td', {}, h('strong', { text: account }), status && status.appliedAddress && status.appliedAddress.toLowerCase() !== account.toLowerCase() ? h('div', { class: 'muted small-text', text: 'signature de ' + status.appliedAddress }) : ''),
          h('td', {}, h('span', { class: 'pill ' + info.kind, text: info.label }), status && status.signatureName ? h('div', { class: 'muted small-text', text: '« ' + status.signatureName + ' »' }) : ''),
          h('td', {}, select));
      });
      return h('div', { class: 'card stack' },
        h('div', { class: 'detail-head' },
          h('div', {}, h('h2', { text: agent.machine + ' — ' + agent.user }),
            h('p', { class: 'muted small-text', text: 'Outlook ' + (agent.officeVersion ? '(registre ' + agent.officeVersion + ')' : 'classique introuvable') + ' · dernier contact ' + since(agent.lastSeenUtc) + (agent.corrections ? ' · signature remise en place ' + agent.corrections + ' fois' : '') })),
          versionPill),
        rows.length
          ? h('div', { class: 'table-wrap' }, h('table', {},
            h('thead', {}, h('tr', {}, ['Compte Outlook', 'État', 'Signature à utiliser'].map((t) => h('th', { text: t })))),
            h('tbody', {}, rows)))
          : h('p', { class: 'muted', text: 'Aucun compte de messagerie trouvé dans Outlook sur ce poste.' }));
    }));
  };
  await draw();
  viewTimer = setInterval(draw, 4000);
}

// ---------- vue : publications ----------

async function renderPublications(main) {
  const res = await api('GET', '/api/publications');
  const items = res.data || [];
  main.replaceChildren(
    h('div', { class: 'page-head' }, h('div', {}, h('h1', { text: 'Publications' }),
      h('p', { class: 'muted', text: 'Chaque publication fige une version signée de toutes les signatures. Les connecteurs et la passerelle n\'appliqueront que des versions publiées. Le « kit passerelle » contient tout ce qu\'il faut pour appliquer une version sur le serveur de la passerelle.' }))),
    items.length
      ? h('div', { class: 'table-wrap' }, h('table', {},
        h('thead', {}, h('tr', {}, ['Version', 'Date', 'Adresses', 'Signatures différentes', 'Sans signature', 'Points d\'attention', 'Changements programmés', 'Passerelle'].map((t) => h('th', { text: t })))),
        h('tbody', {}, items.map((p) => h('tr', {},
          h('td', {}, h('strong', { text: String(p.version) })),
          h('td', { text: new Date(p.publishedAtUtc).toLocaleString('fr-FR') }),
          h('td', { text: String(p.addresses) }),
          h('td', { text: String(p.variants) }),
          h('td', { text: String(p.withoutSignature) }),
          h('td', { text: String((p.warnings || []).length) }),
          h('td', { class: 'small-text', text: (p.scheduledChanges || []).length ? p.scheduledChanges.map(frDate).join(', ') : '—' }),
          h('td', {}, h('a', { class: 'button-link', href: '/api/publications/' + p.version + '/kit', download: 'sigmgr-kit-passerelle-v' + p.version + '.zip', text: 'Télécharger le kit' })))))))
      : h('p', { class: 'empty', text: 'Aucune publication pour l\'instant. Cliquez sur « Publier » en haut à droite.' }));
}

// ---------- publication ----------

async function publish() {
  const button = document.getElementById('publish-button');
  button.disabled = true;
  try {
    const r = await api('POST', '/api/publish');
    if (r.ok) {
      toast('Version ' + r.data.version + ' publiée : ' + r.data.addresses + ' adresses, ' + r.data.variants + ' signatures.');
      await refreshStatus();
      if (location.hash.startsWith('#/publications')) await navigate(); else location.hash = '#/publications';
    } else {
      const main = document.getElementById('view');
      main.prepend(h('div', { class: 'card stack', style: 'margin-bottom:16px' }, h('h2', { text: 'Publication impossible' }), issuesList(r.data && r.data.issues)));
      toast('Publication impossible : voir les erreurs.', true);
    }
  } finally {
    button.disabled = false;
  }
}

// ---------- démarrage ----------

document.querySelectorAll('.nav-item').forEach((b) => b.addEventListener('click', () => { location.hash = '#/' + b.dataset.view; }));
document.getElementById('publish-button').addEventListener('click', publish);
window.addEventListener('hashchange', navigate);
refreshStatus();
navigate();
