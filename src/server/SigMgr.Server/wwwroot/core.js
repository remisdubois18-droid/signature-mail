// Console Signature Manager — JavaScript natif, sans dépendance.
// Règle de sécurité : aucune donnée n'est insérée via innerHTML ; tout passe par textContent / attributs.
// Le HTML des signatures (déjà assaini par le serveur) n'est affiché que dans une iframe « sandbox ».

export const CSRF_HEADER = 'X-SigMgr-Csrf';
export const FIELDS = [
  ['displayName', 'Nom affiché'], ['givenName', 'Prénom'], ['surname', 'Nom'], ['jobTitle', 'Fonction'],
  ['department', 'Service'], ['company', 'Société'], ['email', 'E-mail'], ['telephone', 'Téléphone'],
  ['mobile', 'Mobile'], ['office', 'Bureau'], ['street', 'Adresse'], ['postalCode', 'Code postal'],
  ['city', 'Ville'], ['country', 'Pays'], ['website', 'Site web'],
];
export const FONTS = [
  'Arial, Helvetica, sans-serif', 'Calibri, Arial, sans-serif', 'Verdana, Geneva, sans-serif',
  'Tahoma, Geneva, sans-serif', 'Trebuchet MS, Arial, sans-serif', 'Georgia, serif', 'Times New Roman, Times, serif',
];
export const BLOCK_TYPES = {
  text: 'Texte',
  field: 'Ligne « libellé : valeur »',
  image: 'Image / logo',
  separator: 'Séparateur',
  spacer: 'Espace',
  links: 'Liens',
  disclaimer: 'Mentions légales',
  columns: 'Colonnes',
};
export const LINK_KINDS = { None: 'Pas de lien', Phone: 'Téléphone', Email: 'E-mail', Url: 'Site web' };

// État partagé entre les écrans (date d'aperçu, minuterie de rafraîchissement de l'écran courant).
export const state = { status: null, directory: [], templates: [], rules: [], lastInput: null, previewDate: '', viewTimer: null };

// ---------- utilitaires ----------

export function h(tag, props = {}, ...children) {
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

export async function api(method, path, body, raw = false) {
  const options = { method, headers: {} };
  // Jeton anti-CSRF : « 1 » en mode poste, jeton de la session en console partagée (chantier console-partagee).
  if (method !== 'GET') options.headers[CSRF_HEADER] = (await session()).csrf || '1';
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
  if (response.status === 401 && data && data.login === true) sessionExpired();
  return { ok: response.ok, status: response.status, data };
}

export let toastTimer;
export function toast(message, isError = false) {
  const el = document.getElementById('toast');
  el.textContent = message;
  el.className = isError ? 'error' : '';
  el.hidden = false;
  clearTimeout(toastTimer);
  toastTimer = setTimeout(() => { el.hidden = true; }, 5000);
}

export function debounce(fn, delay) {
  let timer;
  return (...args) => { clearTimeout(timer); timer = setTimeout(() => fn(...args), delay); };
}

export function issuesList(issues) {
  if (!issues || issues.length === 0) return h('div', { class: 'ok-box', text: 'Aucun problème détecté.' });
  return h('ul', { class: 'issues' }, issues.map((i) => {
    const severity = String(i.severity).toLowerCase();
    const where = i.location || i.subject || i.ruleId || '';
    return h('li', { class: severity === 'error' ? 'error' : 'warning' },
      (severity === 'error' ? 'Erreur' : 'Attention') + (where ? ' — ' + where : '') + ' : ' + i.message);
  }));
}

// Images envoyées depuis le PC : « asset:… » dans la signature, servies par la console pour l'aperçu.
export function showAssets(html) {
  return (html || '').replace(/(["'])asset:([0-9a-f]{32}\.(?:png|jpg|gif))\1/g, '$1/api/assets/$2$1');
}

// Envoie une image choisie sur le PC ; renvoie { source, width, height } ou null (message déjà affiché).
export async function uploadImage(file) {
  if (!file) return null;
  if (file.size > 1024 * 1024) { toast('Image trop volumineuse (1 Mo au plus) : réduisez-la avant de l\'envoyer.', true); return null; }
  const r = await api('POST', '/api/assets', file, true);
  if (!r.ok) { toast((r.data && r.data.message) || 'Image refusée.', true); return null; }
  return r.data;
}

// Taille d'affichage raisonnable pour une signature (largeur 200 px au plus, proportions conservées).
export function fitImage(width, height, maxWidth = 200, maxHeight = 400) {
  const ratio = Math.min(1, maxWidth / width, maxHeight / height);
  return { widthPx: Math.max(1, Math.round(width * ratio)), heightPx: Math.max(1, Math.round(height * ratio)) };
}

export function imagePicker(onPicked, label) {
  const input = h('input', { type: 'file', accept: 'image/png,image/jpeg,image/gif', hidden: true });
  input.addEventListener('change', async () => {
    const result = await uploadImage(input.files[0]);
    input.value = '';
    if (result) onPicked(result);
  });
  return h('span', {}, input, h('button', { type: 'button', class: 'small', onclick: () => input.click(), text: label }));
}

export function previewFrame(html) {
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

export function groupsFromDirectory() {
  return [...new Set(state.directory.flatMap((p) => p.groups || []))].sort((a, b) => a.localeCompare(b, 'fr'));
}

export function personName(p) {
  return (p.fields && p.fields.displayName) || p.email;
}

export async function refreshStatus() {
  const res = await api('GET', '/api/status');
  if (!res.ok) return;
  state.status = res.data;
  const s = res.data;
  document.getElementById('status-line').textContent =
    (s.lastPublishedVersion > 0 ? 'Version publiée : ' + s.lastPublishedVersion : 'Jamais publié')
    + ' · ' + s.persons + ' personnes · ' + s.templates + ' modèles · ' + s.rules + ' règles';
}

export async function loadAll() {
  const [directory, templates, rules] = await Promise.all([api('GET', '/api/directory'), api('GET', '/api/templates'), api('GET', '/api/rules')]);
  // Réponses refusées (session expirée en console partagée) : listes vides, l'écran de connexion s'affiche.
  state.directory = Array.isArray(directory.data) ? directory.data : [];
  state.templates = Array.isArray(templates.data) ? templates.data : [];
  state.rules = (rules.data && Array.isArray(rules.data.rules)) ? rules.data.rules : [];
}

export function isoToday() {
  const d = new Date();
  return d.getFullYear() + '-' + String(d.getMonth() + 1).padStart(2, '0') + '-' + String(d.getDate()).padStart(2, '0');
}

export function frDate(iso) {
  const [y, m, d] = iso.split('-');
  return d + '/' + m + '/' + y;
}

// ---------- navigation (les écrans s'enregistrent dans app.js) ----------

export const registry = {};

export function registerViews(map) {
  Object.assign(registry, map);
}

export async function navigate() {
  clearInterval(state.viewTimer);
  state.viewTimer = null;
  const [name, arg] = (location.hash.replace(/^#\/?/, '') || 'result').split('/');
  const view = registry[name] ? name : 'result';
  document.querySelectorAll('.nav-item').forEach((b) => {
    if (b.dataset.view === view) b.setAttribute('aria-current', 'page'); else b.removeAttribute('aria-current');
  });
  const main = document.getElementById('view');
  main.replaceChildren(h('p', { class: 'muted', text: 'Chargement…' }));
  await loadAll();
  await registry[view](main, arg ? decodeURIComponent(arg) : undefined);
  main.focus();
}

// --- chantier console-partagee ---
// Session de la console : mode poste (sans identifiant) ou console partagée (administrateur connecté, jeton anti-CSRF).
let sessionPromise = null;
export function session() {
  if (!sessionPromise) {
    sessionPromise = fetch('/api/session', { credentials: 'same-origin' })
      .then((r) => (r.ok ? r.json() : { mode: 'poste' }))
      .catch(() => ({ mode: 'poste' }));
  }
  return sessionPromise;
}

// Session expirée (console partagée) : écran de connexion par-dessus la page.
function sessionExpired() {
  import('./view-login.js').then((m) => m.showLogin({ expired: true, setupRequired: false })).catch(() => {});
}
