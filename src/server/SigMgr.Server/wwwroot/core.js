// Console Signature Manager — JavaScript natif, sans dépendance.
// Règle de sécurité : aucune donnée n'est insérée via innerHTML ; tout passe par textContent / attributs.
// Le HTML des signatures (déjà assaini par le serveur) n'est affiché que dans une iframe « sandbox ».

export const CSRF_HEADER = 'X-SigMgr-Csrf';
export const FIELDS = [
  ['displayName', 'Nom affiché'], ['givenName', 'Prénom'], ['surname', 'Nom'], ['jobTitle', 'Fonction'],
  ['department', 'Service'], ['company', 'Société'], ['email', 'E-mail'], ['telephone', 'Téléphone'],
  ['internalPhone', 'Téléphone interne'], ['mobile', 'Mobile'], ['office', 'Bureau'], ['street', 'Adresse'], ['postalCode', 'Code postal'],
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
// ruleStates : état de chaque règle par rapport au dernier envoi (« draft », « new », « changed », « sent ») ;
// ruleStamps : auteur et heure de la dernière modification ; rulesRevision : contrôle « un collègue a modifié entre-temps ».
export const state = { status: null, directory: [], templates: [], rules: [], ruleStates: {}, ruleStamps: {}, rulesRevision: null, lastInput: null, previewDate: '', viewTimer: null };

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
  if (method !== 'GET' && response.ok) statusMayHaveChanged();
  return { ok: response.ok, status: response.status, data };
}

export let toastTimer;
// Notification courte (en bas à droite). Voir aussi notify() (chantier admin-ux) pour plus d'options.
export function toast(message, isError = false) {
  notify(message, { kind: isError ? 'error' : 'success' });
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

// Complément (bannière, logo…) ajouté sous la signature que la personne écrit dans Outlook : sa place est montrée au-dessus.
export function personalPlaceholder(name) {
  const escape = (t) => String(t || '').replace(/[&<>"']/g, (c) => ({ '&': '&amp;', '<': '&lt;', '>': '&gt;', '"': '&quot;', '\'': '&#39;' }[c]));
  return '<div style="border:1px dashed #9aa4b2;border-radius:6px;padding:8px 10px;margin:0 0 6px;color:#6b7686;font-family:Arial,sans-serif;font-size:12px;background:#f7f8fa">'
    + '<strong>Signature écrite' + (name ? ' par ' + escape(name) : '') + ' dans Outlook</strong><br>Reprise telle quelle sur son poste, jamais modifiée ; le complément s\'ajoute dessous.</div>';
}

// options.personal : nom de la personne quand la signature est un complément (place de sa signature personnelle).
export function previewFrame(html, options = {}) {
  if (options.personal !== undefined && options.personal !== null && options.personal !== false) html = personalPlaceholder(options.personal === true ? '' : options.personal) + (html || '');
  html = showAssets(html);
  const doc = '<!doctype html><html><head><meta charset="utf-8"></head><body style="margin:12px;font-family:Arial,sans-serif">'
    + '<p style="color:#555;font-size:13px;margin:0 0 12px">Bonjour,<br><br>Voici les éléments demandés.<br><br>Cordialement,</p>'
    + (html || '<p style="color:#999">Aucune signature.</p>') + '</body></html>';
  // « allow-same-origin » sans « allow-scripts » : aucun script ne peut s'exécuter dans l'aperçu,
  // mais la console peut mesurer la hauteur du contenu pour afficher la signature en entier.
  const frame = h('iframe', { class: 'preview-frame', sandbox: 'allow-same-origin', title: 'Aperçu de la signature', srcdoc: doc });
  frame.addEventListener('load', () => {
    const body = frame.contentDocument && frame.contentDocument.documentElement;
    if (!body) return;
    // options.fit : contenu plus large que l'aperçu (images côte à côte, grande bannière) réduit pour être vu en entier.
    if (options.fit && frame.clientWidth > 0 && body.scrollWidth > frame.clientWidth + 2) frame.contentDocument.body.style.zoom = String(Math.max(0.3, frame.clientWidth / body.scrollWidth));
    frame.style.height = (body.scrollHeight + 8) + 'px';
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
  renderPublishState(res.data);
}

export async function loadAll() {
  const [directory, templates, rules] = await Promise.all([api('GET', '/api/directory'), api('GET', '/api/templates'), api('GET', '/api/rules')]);
  // Réponses refusées (session expirée en console partagée) : listes vides, l'écran de connexion s'affiche.
  state.directory = Array.isArray(directory.data) ? directory.data : [];
  state.templates = Array.isArray(templates.data) ? templates.data : [];
  state.rules = (rules.data && Array.isArray(rules.data.rules)) ? rules.data.rules : [];
  state.ruleStates = (rules.data && rules.data.states) || {};
  state.ruleStamps = (rules.data && rules.data.stamps) || {};
  state.rulesRevision = (rules.data && rules.data.revision) || null;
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

let navToken = 0;

// Adresse d'un écran : #/vue[/détail][?clé=valeur&…] (filtres, modèle présélectionné…).
export function parseRoute(hash = location.hash) {
  const raw = String(hash || '').replace(/^#\/?/, '');
  const at = raw.indexOf('?');
  const path = at >= 0 ? raw.slice(0, at) : raw;
  const params = new URLSearchParams(at >= 0 ? raw.slice(at + 1) : '');
  const slash = path.indexOf('/');
  const name = slash >= 0 ? path.slice(0, slash) : path;
  const arg = slash >= 0 ? path.slice(slash + 1) : '';
  return { name, detail: arg ? decodeURIComponent(arg) : undefined, params };
}

// Paramètres de l'adresse de l'écran courant (URLSearchParams).
export function routeParams() { return parseRoute().params; }

// Adresse d'un écran avec paramètres : routeHref('result', 'template:x', { date: '2026-03-01' }).
export function routeHref(view, detail, params) {
  const query = new URLSearchParams();
  for (const [k, v] of Object.entries(params || {})) if (v !== undefined && v !== null && v !== '') query.set(k, String(v));
  const q = query.toString();
  return '#/' + view + (detail ? '/' + encodeURIComponent(detail) : '') + (q ? '?' + q : '');
}

// ---------- retour à la position précédente ----------
// Un lien « contextuel » (Voir les bénéficiaires, Ouvrir la règle…) retient d'où l'on vient : l'écran d'arrivée affiche
// « ← Retour à … » dans l'en-tête, qui ramène à l'écran de départ, filtres et défilement compris.
const RETURN_KEY = 'sigmgr.retour';
const RESTORE_KEY = 'sigmgr.restaurer';
const sameHash = (a, b) => String(a || '').replace(/^#\/?/, '') === String(b || '').replace(/^#\/?/, '');
// Vrai si l'écran courant est bien la cible d'un lien, même s'il a ajouté ses propres filtres à l'adresse.
function hashCovers(target, current) {
  if (sameHash(target, current)) return true;
  const t = parseRoute(target);
  const c = parseRoute(current);
  if (t.name !== c.name || (t.detail || '') !== (c.detail || '')) return false;
  for (const [key, value] of t.params) if (c.params.get(key) !== value) return false;
  return true;
}

function readSession(key) {
  try { return JSON.parse(sessionStorage.getItem(key) || 'null'); } catch { return null; }
}
function writeSession(key, value) {
  try { if (value === null) sessionStorage.removeItem(key); else sessionStorage.setItem(key, JSON.stringify(value)); } catch { /* facultatif */ }
}

// Libellé du point de retour donné par l'écran courant (« fiche de Camille Rousseau »), remis à zéro à chaque écran.
export function setPlaceLabel(label) { state.placeLabel = label || null; }

export function currentPlaceLabel() {
  if (state.placeLabel) return state.placeLabel;
  const { name, detail } = parseRoute();
  const meta = viewMeta[name] || viewMeta[state.currentView] || {};
  const detailLabel = detail && meta.detail ? meta.detail(detail) : null;
  return detailLabel ? (meta.label || '') + ' « ' + detailLabel + ' »' : (meta.label || 'l\'écran précédent');
}

// Pile des points de retour (plusieurs niveaux : liste → fiche → affectation → retour fiche → retour liste).
function returnStack() {
  const stored = readSession(RETURN_KEY);
  return Array.isArray(stored) ? stored : [];
}

// Retient l'écran courant comme point de retour pour l'adresse cible.
export function rememberReturn(target, label) {
  const from = location.hash || '#/home';
  // On repart de l'écran courant : les niveaux qui n'y mènent plus sont oubliés.
  let stack = returnStack();
  const here = stack.findIndex((e) => hashCovers(e.to, from));
  stack = here >= 0 ? stack.slice(0, here + 1) : [];
  stack.push({ to: target, from, label: label || currentPlaceLabel(), scroll: Math.round(window.scrollY) });
  writeSession(RETURN_KEY, stack.slice(-10));
}

// Lien vers un autre écran qui garde la possibilité de revenir ici (label : libellé du retour, sinon celui de l'écran).
export function contextLink({ href, text, className = 'date-link', title, children, attrs = {}, label }) {
  return h('a', { href, class: className, title, onclick: () => rememberReturn(href, label), ...attrs }, text ? h('span', { text }) : null, ...(children || []));
}

// Va vers un écran en gardant le retour (pour les boutons).
export function goWithReturn(href) {
  rememberReturn(href);
  location.hash = href;
}

// arrived : adresse au moment de la navigation (l'écran peut ensuite la réécrire : filtres, forme canonique).
function renderBackLink(arrived) {
  const holder = document.getElementById('back-link');
  if (!holder) return;
  const stack = returnStack();
  const view = parseRoute(location.hash).name;
  const top = stack.length - 1;
  let index = stack.map((e) => hashCovers(e.to, arrived) || hashCovers(e.to, location.hash)).lastIndexOf(true);
  // Même écran que la cible déjà atteinte (l'écran a changé ses filtres et s'est redessiné) : le retour reste proposé.
  if (index < 0 && top >= 0 && stack[top].reached === view) index = top;
  if (index < 0) { holder.replaceChildren(); holder.hidden = true; return; }
  if (stack[index].reached !== view) { stack[index].reached = view; writeSession(RETURN_KEY, stack); }
  const back = stack[index];
  holder.hidden = false;
  holder.replaceChildren(h('a', {
    href: back.from, class: 'back-chip', title: 'Revenir à ' + back.label,
    onclick: () => { writeSession(RESTORE_KEY, { hash: back.from, scroll: back.scroll }); writeSession(RETURN_KEY, stack.slice(0, index)); },
  }, icon('arrow', { className: 'flip' }), h('span', { text: 'Retour : ' + back.label })));
}

function restoreScroll() {
  const restore = readSession(RESTORE_KEY);
  if (!restore || !sameHash(restore.hash, location.hash)) return;
  writeSession(RESTORE_KEY, null);
  requestAnimationFrame(() => window.scrollTo(0, restore.scroll || 0));
}

export async function navigate() {
  clearInterval(state.viewTimer);
  state.viewTimer = null;
  leaveGuard = null;
  leaveSave = null;
  state.placeLabel = null;
  const token = ++navToken;
  const arrived = location.hash;
  const fallback = registry[DEFAULT_VIEW] ? DEFAULT_VIEW : 'result';
  const route = parseRoute(location.hash || '#/' + fallback);
  const view = registry[route.name] ? route.name : fallback;
  const detail = route.detail;
  state.route = { view, detail, params: route.params };
  state.currentView = view;
  document.body.dataset.view = view;
  // Écrans rangés sous une entrée du menu (Tester la passerelle → Réglages, assistants → Accueil…).
  const menuView = (viewMeta[view] && viewMeta[view].menu) || view;
  document.querySelectorAll('.nav-item').forEach((b) => {
    if (b.dataset.view === menuView) b.setAttribute('aria-current', 'page'); else b.removeAttribute('aria-current');
  });
  closeSidebar(false);
  renderBreadcrumb(view, detail);
  const main = document.getElementById('view');
  // Chaque écran dessine dans son propre conteneur : un écran quitté qui termine un chargement en retard écrit dans
  // un conteneur détaché, jamais par-dessus l'écran suivant.
  const host = h('div', { class: 'view-host', 'data-view': view });
  main.replaceChildren(host);
  host.replaceChildren(loading());
  await loadAll();
  if (token !== navToken) return; // l'utilisateur a déjà changé d'écran
  await registry[view](host, detail, route.params);
  if (token !== navToken) return;
  renderBreadcrumb(view, detail);
  renderBackLink(arrived);
  // Le curseur va sur l'écran, sauf si l'écran l'a déjà placé sur un de ses champs.
  if (!main.contains(document.activeElement) || document.activeElement === main) main.focus({ preventScroll: true });
  restoreScroll();
}

// --- chantier admin-ux : coque de la console et système de design ---
// Composants communs, tous construits par le DOM (aucun innerHTML). API additive : les écrans existants
// continuent d'utiliser h(), toast(), api()… ; les nouveaux écrans peuvent s'appuyer sur ce qui suit.

export const DEFAULT_VIEW = 'home';
const SVG_NS = 'http://www.w3.org/2000/svg';

// Libellés des écrans pour le fil d'Ariane et le titre de l'onglet. Un écran ajouté plus tard s'inscrit avec registerViewMeta().
export const viewMeta = {
  home: { label: 'Accueil' },
  templates: { label: 'Signatures et bannières', detail: (id) => (id === 'nouveau' ? 'Nouvelle signature' : (state.templates.find((t) => t.id === id) || {}).name || 'Modifier') },
  rules: { label: 'Destinataires et périodes', detail: (id) => (state.rules.find((r) => r.id === id) || {}).name || 'Destinataires' },
  result: { label: 'Signature de chacun', menu: 'rules' },
  directory: { label: 'Personnes et services', detail: (id) => (['import', 'ad'].includes(id) ? (id === 'ad' ? 'Active Directory' : 'Importer un fichier') : (state.directory.find((p) => p.id === id) ? personName(state.directory.find((p) => p.id === id)) : 'Fiche')) },
  agents: { label: 'PC équipés', detail: () => 'Fiche du PC' },
  publications: { label: 'Envois aux PC', detail: (v) => 'Envoi n° ' + v },
  settings: { label: 'Réglages' },
  simulator: { label: 'Tester la passerelle', detail: (address) => address, menu: 'settings' },
  admins: { label: 'Comptes et sécurité' },
  banniere: { label: 'Ajouter une bannière', menu: 'home', detail: (id) => (state.rules.find((r) => r.id === id) || {}).name || 'Bannière' },
  image: { label: 'Retirer ou remplacer une image', menu: 'home', detail: (id) => (state.rules.find((r) => r.id === id) || {}).name || 'Image' },
  campagne: { label: 'Destinataires et périodes', menu: 'rules', detail: (id) => (state.rules.find((r) => r.id === id) || {}).name || 'Campagne' },
};

export function registerViewMeta(name, meta) {
  viewMeta[name] = { ...(viewMeta[name] || {}), ...meta };
}

// Icône du jeu de la console (symboles « i-… » de index.html). Décorative sauf si label est donné.
export function icon(name, { label, className } = {}) {
  const svg = document.createElementNS(SVG_NS, 'svg');
  svg.setAttribute('class', 'icon' + (className ? ' ' + className : ''));
  if (label) { svg.setAttribute('role', 'img'); svg.setAttribute('aria-label', label); } else svg.setAttribute('aria-hidden', 'true');
  svg.setAttribute('focusable', 'false');
  const use = document.createElementNS(SVG_NS, 'use');
  use.setAttribute('href', '#i-' + name);
  svg.append(use);
  return svg;
}

// Bouton : kind = 'primary' | 'danger' | 'ghost' | '' ; size = 'small' | ''.
export function button({ label, icon: iconName, kind = '', size = '', onClick, type = 'button', title, disabled, id, attrs = {} }) {
  const classes = [kind, size].filter(Boolean).join(' ');
  return h('button', { type, class: classes || undefined, id, title, disabled: disabled || undefined, onclick: onClick, ...attrs },
    iconName ? icon(iconName) : null, h('span', { text: label }));
}

// Lien présenté comme un bouton (navigation interne).
export function linkButton({ label, href, icon: iconName, kind = '' }) {
  return h('a', { class: 'btn-link' + (kind ? ' ' + kind : ''), href }, iconName ? icon(iconName) : null, h('span', { text: label }));
}

// Badge d'état : kind = 'ok' | 'warning' | 'danger' | 'info' | 'neutral'.
export function badge(text, kind = 'neutral') {
  return h('span', { class: 'pill ' + kind, text });
}

// Aide repliée : un petit « ? » qui déplie une explication (au lieu d'un paragraphe toujours affiché).
let helpCounter = 0;
export function helpTip(content, { label = 'Comment ça marche ?' } = {}) {
  const id = 'aide-' + (++helpCounter);
  const box = h('div', { class: 'help-box', id, hidden: true }, ...(Array.isArray(content) ? content : [content]).map((c) => (c instanceof Node ? c : h('p', { text: c }))));
  const toggle = h('button', { type: 'button', class: 'help-toggle', 'aria-expanded': 'false', 'aria-controls': id, title: label },
    h('span', { class: 'help-mark', 'aria-hidden': 'true', text: '?' }), h('span', { class: 'help-label', text: label }));
  toggle.addEventListener('click', () => {
    const open = box.hidden;
    box.hidden = !open;
    toggle.setAttribute('aria-expanded', String(open));
  });
  return h('div', { class: 'help-tip' }, toggle, box);
}

// En-tête d'écran : un titre, au plus une phrase courte ; les explications longues vont dans help (repliées).
export function pageHeader({ title, description, actions, help }) {
  return h('div', { class: 'page-head' },
    h('div', { class: 'page-head-text' }, h('h1', { text: title }), description ? h('p', { class: 'muted', text: description }) : null, help ? helpTip(help) : null),
    actions && actions.length ? h('div', { class: 'row page-actions' }, actions) : null);
}

export function card({ title, description, actions, body = [], className = '', headingLevel = 'h2', id }) {
  const head = title || (actions && actions.length)
    ? h('div', { class: 'card-head' },
      h('div', {}, title ? h(headingLevel, { class: 'card-title', text: title }) : null, description ? h('p', { class: 'muted small-text card-desc', text: description }) : null),
      actions && actions.length ? h('div', { class: 'row' }, actions) : null)
    : null;
  return h('section', { class: 'card ' + className, id }, head, h('div', { class: 'card-body' }, body));
}

export function emptyState({ icon: iconName = 'info', title, text, action }) {
  return h('div', { class: 'empty-state' },
    h('div', { class: 'empty-icon' }, icon(iconName)),
    title ? h('p', { class: 'empty-title', text: title }) : null,
    text ? h('p', { class: 'muted', text }) : null,
    action || null);
}

export function loading(text = 'Chargement…') {
  return h('div', { class: 'loading', role: 'status' }, h('span', { class: 'spinner', 'aria-hidden': 'true' }), h('span', { text }));
}

export function stat({ label, value, hint, href, icon: iconName, tone = '' }) {
  const content = [
    h('div', { class: 'stat-top' }, iconName ? h('span', { class: 'stat-icon' }, icon(iconName)) : null, h('span', { class: 'stat-label', text: label })),
    h('div', { class: 'stat-value', text: String(value) }),
    hint ? h('div', { class: 'stat-hint', text: hint }) : null,
  ];
  return href ? h('a', { class: 'stat ' + tone, href }, content) : h('div', { class: 'stat ' + tone }, content);
}

let fieldCounter = 0;
// Champ de formulaire libellé : control est un <input>/<select>/<textarea> ; l'identifiant est créé si besoin.
export function field({ label, control, help, optional }) {
  if (!control.id) control.id = 'f-' + (++fieldCounter);
  const helpId = help ? control.id + '-aide' : null;
  if (helpId) control.setAttribute('aria-describedby', helpId);
  return h('div', { class: 'field' },
    h('label', { for: control.id }, label, optional ? h('span', { class: 'optional', text: ' (facultatif)' }) : null),
    control,
    help ? h('p', { class: 'field-help', id: helpId, text: help }) : null);
}

// Interrupteur (case à cocher présentée en bascule, rôle « switch »).
export function switchInput({ id, checked, label, description, onChange }) {
  const input = h('input', { type: 'checkbox', role: 'switch', id: id || 'sw-' + (++fieldCounter), checked: Boolean(checked), class: 'switch-input' });
  if (onChange) input.addEventListener('change', () => onChange(input.checked));
  const descId = description ? input.id + '-aide' : null;
  if (descId) input.setAttribute('aria-describedby', descId);
  return h('div', { class: 'switch-row' },
    input,
    h('div', {}, h('label', { for: input.id, class: 'switch-label', text: label }), description ? h('p', { class: 'field-help', id: descId, text: description }) : null));
}

// ---------- notifications ----------

export function notify(message, { kind = 'info', timeout } = {}) {
  const region = document.getElementById('toast');
  if (!region) return null;
  const icons = { success: 'ok', error: 'error', warning: 'alert', info: 'info' };
  const item = h('div', { class: 'notification ' + kind, role: kind === 'error' ? 'alert' : undefined },
    icon(icons[kind] || 'info'), h('p', { text: message }));
  const close = () => { item.classList.add('leaving'); setTimeout(() => item.remove(), 180); };
  item.append(h('button', { type: 'button', class: 'icon-button', 'aria-label': 'Fermer la notification', onclick: close }, icon('close')));
  region.append(item);
  while (region.children.length > 4) region.firstElementChild.remove();
  let timer = setTimeout(close, timeout || (kind === 'error' ? 10000 : 6000));
  item.addEventListener('mouseenter', () => clearTimeout(timer));
  item.addEventListener('mouseleave', () => { timer = setTimeout(close, 3000); });
  return item;
}

// ---------- fenêtres (remplacent window.confirm / alert / prompt) ----------

let dialogCounter = 0;

function openDialog({ title, body = [], actions = [], className = '', onCancelValue = '' }) {
  const titleId = 'dlg-' + (++dialogCounter);
  const dialog = h('dialog', { class: 'dialog ' + className, 'aria-labelledby': titleId },
    h('div', { class: 'dialog-head' }, h('h2', { id: titleId, text: title })),
    h('div', { class: 'dialog-body' }, body),
    actions.length ? h('div', { class: 'dialog-actions' }, actions) : null);
  const opener = document.activeElement;
  dialog.addEventListener('cancel', () => { dialog.returnValue = onCancelValue; });
  dialog.addEventListener('click', (e) => { if (e.target === dialog) dialog.close(onCancelValue); });
  document.body.append(dialog);
  dialog.showModal();
  const result = new Promise((resolve) => dialog.addEventListener('close', () => {
    dialog.remove();
    if (opener && opener.isConnected && typeof opener.focus === 'function') opener.focus();
    resolve(dialog.returnValue);
  }));
  return { dialog, result };
}

function asParagraphs(message) {
  if (message === undefined || message === null) return [];
  return (Array.isArray(message) ? message : [message]).map((m) => (m instanceof Node ? m : h('p', { text: m })));
}

// Demande de confirmation. Renvoie une promesse : true si l'utilisateur confirme.
export async function confirmDialog({ title, message, details, confirmLabel = 'Confirmer', cancelLabel = 'Annuler', danger = false }) {
  let dialog;
  const cancel = h('button', { type: 'button', onclick: () => dialog.close(''), text: cancelLabel, autofocus: danger || undefined });
  const ok = h('button', { type: 'button', class: danger ? 'danger-solid' : 'primary', onclick: () => dialog.close('ok'), text: confirmLabel, autofocus: !danger || undefined });
  const opened = openDialog({ title, body: [...asParagraphs(message), details || null], actions: [cancel, ok], className: danger ? 'dialog-danger' : '' });
  dialog = opened.dialog;
  return (await opened.result) === 'ok';
}

// Message important à lire (un seul bouton).
export async function alertDialog({ title, message, details, closeLabel = 'Fermer', actions = [], className = '' }) {
  let dialog;
  const close = h('button', { type: 'button', class: 'primary', onclick: () => dialog.close('ok'), text: closeLabel, autofocus: true });
  const opened = openDialog({ title, body: [...asParagraphs(message), details || null], actions: [...actions, close], className });
  dialog = opened.dialog;
  await opened.result;
}

// Saisie d'un texte (renommer…). Renvoie le texte, ou null si annulé. validate(texte) renvoie un message d'erreur ou rien.
export async function promptDialog({ title, label, value = '', confirmLabel = 'Valider', cancelLabel = 'Annuler', validate, help }) {
  let dialog;
  const input = h('input', { type: 'text', value, autofocus: true, required: true });
  const error = h('p', { class: 'field-error', role: 'alert', hidden: true });
  const submit = () => {
    const message = validate ? validate(input.value.trim()) : (input.value.trim() ? '' : 'Ce champ est obligatoire.');
    if (message) { error.textContent = message; error.hidden = false; input.setAttribute('aria-invalid', 'true'); input.focus(); return; }
    dialog.close('ok');
  };
  input.addEventListener('keydown', (e) => { if (e.key === 'Enter') { e.preventDefault(); submit(); } });
  const opened = openDialog({
    title,
    body: [field({ label, control: input, help }), error],
    actions: [h('button', { type: 'button', onclick: () => dialog.close(''), text: cancelLabel }), h('button', { type: 'button', class: 'primary', onclick: submit, text: confirmLabel })],
  });
  dialog = opened.dialog;
  return (await opened.result) === 'ok' ? input.value.trim() : null;
}

// Panneau latéral (fiche, détail, formulaire) : s'ouvre à droite, se ferme par Échap, le bouton ✕ ou un clic à côté.
export function sidePanel({ title, description, body = [], footer = [], onClose }) {
  const titleId = 'panel-' + (++dialogCounter);
  const content = h('div', { class: 'panel-body' }, body);
  const panel = h('dialog', { class: 'side-panel', 'aria-labelledby': titleId },
    h('div', { class: 'panel-head' },
      h('div', {}, h('h2', { id: titleId, text: title }), description ? h('p', { class: 'muted small-text', text: description }) : null),
      h('button', { type: 'button', class: 'icon-button', 'aria-label': 'Fermer le panneau', onclick: () => panel.close() }, icon('close'))),
    content,
    footer.length ? h('div', { class: 'panel-foot' }, footer) : null);
  const opener = document.activeElement;
  panel.addEventListener('click', (e) => { if (e.target === panel) panel.close(); });
  panel.addEventListener('close', () => {
    panel.remove();
    if (opener && opener.isConnected && typeof opener.focus === 'function') opener.focus();
    if (onClose) onClose();
  });
  document.body.append(panel);
  panel.showModal();
  return { element: panel, body: content, close: () => panel.close() };
}

// ---------- tableau : tri, recherche, compteur, état vide ----------

const fold = (text) => String(text === undefined || text === null ? '' : text).normalize('NFD').replace(/[̀-ͯ]/g, '').toLowerCase();

// columns : [{ key, label, value: (ligne) => valeur triable/recherchable, render: (ligne) => nœud ou texte, sortable, className }]
// Renvoie un élément ; element.setRows(lignes) remplace les données sans perdre la recherche ni le tri.
export function dataTable({ columns, rows = [], searchable = true, searchPlaceholder = 'Rechercher…', searchLabel = 'Rechercher dans le tableau', emptyText = 'Aucun élément.', noMatchText = 'Aucun résultat pour cette recherche.', onRowClick, rowLabel, initialSort, toolbar = [], countLabel = (n) => n + (n > 1 ? ' éléments' : ' élément') }) {
  let data = rows;
  let query = '';
  let sort = initialSort || null; // { key, dir: 1 | -1 }
  const valueOf = (col, row) => (col.value ? col.value(row) : row[col.key]);
  const tbody = h('tbody');
  const count = h('span', { class: 'muted small-text table-count', 'aria-live': 'polite' });
  const headRow = h('tr');
  const empty = h('div', { class: 'table-empty', hidden: true });

  const drawHead = () => {
    headRow.replaceChildren(...columns.map((col) => {
      const sortable = col.sortable !== false && col.label;
      const active = sort && sort.key === col.key;
      const th = h('th', { scope: 'col', class: col.className, 'aria-sort': active ? (sort.dir > 0 ? 'ascending' : 'descending') : (sortable ? 'none' : undefined) });
      if (!sortable) { th.textContent = col.label || ''; return th; }
      th.append(h('button', {
        type: 'button', class: 'sort-button',
        onclick: () => { sort = active ? { key: col.key, dir: -sort.dir } : { key: col.key, dir: 1 }; drawHead(); drawBody(); },
      }, h('span', { text: col.label }), icon(active ? (sort.dir > 0 ? 'sort-asc' : 'sort-desc') : 'sort')));
      return th;
    }));
  };

  const drawBody = () => {
    const q = fold(query.trim());
    let list = q ? data.filter((row) => columns.some((col) => col.searchable !== false && fold(valueOf(col, row)).includes(q))) : data.slice();
    if (sort) {
      const col = columns.find((c) => c.key === sort.key);
      if (col) {
        list.sort((a, b) => {
          const va = valueOf(col, a); const vb = valueOf(col, b);
          if (typeof va === 'number' && typeof vb === 'number') return (va - vb) * sort.dir;
          return String(va === undefined || va === null ? '' : va).localeCompare(String(vb === undefined || vb === null ? '' : vb), 'fr', { numeric: true, sensitivity: 'base' }) * sort.dir;
        });
      }
    }
    tbody.replaceChildren(...list.map((row) => {
      const tr = h('tr', {}, columns.map((col) => {
        const content = col.render ? col.render(row) : valueOf(col, row);
        return h('td', { class: col.className }, content === undefined || content === null || content === '' ? '—' : content);
      }));
      if (onRowClick) {
        tr.className = 'selectable';
        tr.tabIndex = 0;
        if (rowLabel) tr.setAttribute('aria-label', rowLabel(row));
        tr.addEventListener('click', (e) => { if (!e.target.closest('a, button, input, select, textarea')) onRowClick(row, tr); });
        tr.addEventListener('keydown', (e) => { if ((e.key === 'Enter' || e.key === ' ') && e.target === tr) { e.preventDefault(); onRowClick(row, tr); } });
      }
      return tr;
    }));
    count.textContent = q ? list.length + ' sur ' + data.length : countLabel(data.length);
    empty.hidden = list.length > 0;
    empty.replaceChildren(emptyState({ icon: q ? 'search' : 'info', text: q ? noMatchText : emptyText }));
    table.hidden = list.length === 0;
  };

  const table = h('table', {}, h('thead', {}, headRow), tbody);
  const search = searchable ? h('div', { class: 'search-box' }, icon('search'), h('input', { type: 'search', placeholder: searchPlaceholder, 'aria-label': searchLabel, oninput: (e) => { query = e.target.value; drawBody(); } })) : null;
  const wrapper = h('div', { class: 'data-table' },
    searchable || toolbar.length ? h('div', { class: 'table-toolbar' }, search, h('div', { class: 'row' }, toolbar), count) : null,
    h('div', { class: 'table-wrap' }, table, empty));
  if (!searchable && !toolbar.length) wrapper.prepend(h('div', { class: 'table-toolbar compact' }, count));
  wrapper.setRows = (next) => { data = next; drawBody(); };
  drawHead();
  drawBody();
  return wrapper;
}

// ---------- dates ----------

export function relativeTime(iso) {
  if (!iso) return '—';
  const seconds = Math.round((Date.now() - new Date(iso).getTime()) / 1000);
  if (seconds < 60) return 'à l\'instant';
  if (seconds < 3600) return 'il y a ' + Math.round(seconds / 60) + ' min';
  if (seconds < 86400) return 'il y a ' + Math.round(seconds / 3600) + ' h';
  const days = Math.round(seconds / 86400);
  return days === 1 ? 'hier' : days < 31 ? 'il y a ' + days + ' jours' : new Date(iso).toLocaleDateString('fr-FR');
}

export function frDateTime(iso) {
  if (!iso) return '—';
  const d = new Date(iso);
  return d.toLocaleDateString('fr-FR') + ' à ' + d.toLocaleTimeString('fr-FR', { hour: '2-digit', minute: '2-digit' });
}

// Heure « 10 h 42 ».
export function hourText(iso) {
  const d = new Date(iso);
  return d.getHours() + ' h ' + String(d.getMinutes()).padStart(2, '0');
}

// Moment précis et lisible : « aujourd'hui à 10 h 42 », « hier à 16 h 10 », « mardi à 16 h 10 », « le 12/11/2026 à 9 h 05 ».
export function momentText(iso) {
  if (!iso) return '—';
  const d = new Date(iso);
  const startOf = (x) => new Date(x.getFullYear(), x.getMonth(), x.getDate()).getTime();
  const days = Math.round((startOf(new Date()) - startOf(d)) / 86400000);
  const at = ' à ' + hourText(iso);
  if (days === 0) return 'aujourd\'hui' + at;
  if (days === 1) return 'hier' + at;
  if (days > 1 && days < 7) return d.toLocaleDateString('fr-FR', { weekday: 'long' }) + at;
  return 'le ' + d.toLocaleDateString('fr-FR') + at;
}

// Ce que sait réellement le support d'un poste : « Dernier retour aujourd'hui à 10 h 42 » / « Aucun retour depuis mardi à 16 h 10 ».
export function lastContactText(iso, { staleMinutes = 30 } = {}) {
  if (!iso) return 'Aucune nouvelle de ce PC pour l\'instant';
  const minutes = (Date.now() - new Date(iso).getTime()) / 60000;
  return minutes > staleMinutes ? 'Aucune nouvelle de ce PC depuis ' + momentText(iso) : 'Dernier retour ' + momentText(iso);
}

// Lecture impossible (réseau, console) : jamais présentée comme « aucun élément ». onRetry : relance la lecture.
export function unavailable({ title = 'Suivi indisponible', text = 'La console n\'a pas pu lire ces informations.', onRetry, id }) {
  return h('div', { class: 'unavailable-box', role: 'status', id },
    icon('alert'),
    h('p', {}, h('strong', { text: title }), ' — ' + text),
    onRetry ? h('button', { type: 'button', class: 'small', text: 'Réessayer', onclick: onRetry }) : null);
}

// ---------- état de publication (en-tête) ----------

export const PART_LABELS = {
  templates: 'les signatures et bannières',
  rules: 'les destinataires et périodes',
  directory: 'les personnes',
  settings: 'les réglages (informations par défaut, fuseau horaire)',
};

export function partsText(parts) {
  const labels = (parts || []).map((p) => PART_LABELS[p] || p);
  if (labels.length <= 1) return labels.join('');
  return labels.slice(0, -1).join(', ') + ' et ' + labels[labels.length - 1];
}

const statusRefreshLater = debounce(() => { refreshStatus(); }, 250);
function statusMayHaveChanged() { statusRefreshLater(); }

function renderPublishState(s) {
  const box = document.getElementById('publish-state');
  const line = document.getElementById('status-line');
  if (!box || !line) return;
  const version = s.lastPublishedVersion || 0;
  let stateName;
  let text;
  const count = s.pendingCount || 0;
  if (version === 0) { stateName = 'never'; text = 'Rien n\'est encore envoyé'; } else if (s.hasUnpublishedChanges === true) { stateName = 'pending'; text = count > 1 ? count + ' changements prêts' : '1 changement prêt'; } else if (s.hasUnpublishedChanges === false) { stateName = 'ok'; text = 'Tout est envoyé'; } else { stateName = 'unknown'; text = 'Envoi n° ' + version; }
  box.dataset.state = stateName;
  line.textContent = text;
  box.title = version > 0
    ? 'Dernier envoi aux PC' + (s.lastPublishedAtUtc ? ' ' + momentText(s.lastPublishedAtUtc) : '') + (stateName === 'pending' ? '. Prêt à envoyer : ' + partsText(s.unpublishedParts) + '.' : '.') + (s.drafts ? ' ' + s.drafts + (s.drafts > 1 ? ' brouillons gardés' : ' brouillon gardé') + ' pour plus tard (non envoyés).' : '')
    : 'Rien n\'a encore été envoyé aux PC : ils n\'ont reçu aucune signature.';
  const button = document.getElementById('publish-button');
  if (button) button.classList.toggle('attention', stateName === 'pending' || stateName === 'never');

  const org = document.getElementById('org-name');
  if (org) org.textContent = s.organizationName || 'Console d\'administration';
  if (s.mode && document.getElementById('mode-badge')) document.getElementById('mode-badge').textContent = s.mode;

  // Un seul rappel des modifications non publiées : la pastille de l'en-tête (cliquable : ouvre le bilan).
  const banner = document.getElementById('unpublished-banner');
  if (banner) banner.hidden = true;
  box.setAttribute('role', 'button');
  box.tabIndex = stateName === 'pending' || stateName === 'never' ? 0 : -1;
  if (!box.dataset.wired) {
    box.dataset.wired = '1';
    const open = () => { if (box.dataset.state === 'pending' || box.dataset.state === 'never') publishNow(); };
    box.addEventListener('click', open);
    box.addEventListener('keydown', (e) => { if (e.key === 'Enter' || e.key === ' ') { e.preventDefault(); open(); } });
  }
  updateTitle();
}

// Publication (bouton de l'en-tête, du tableau de bord, du bandeau) : saisie en cours enregistrée d'abord, puis revue
// d'impact (view-publish.js), confirmation, puis suivi de la publication.
// options : { focus, ready: [identifiants de brouillons à envoyer], highlight: { rules: [], templates: [] }, title }.
export async function publishNow(options) {
  const m = await import('./view-publish.js');
  return m.publishFlow(options && (options.focus || options.ready || options.highlight) ? options : undefined);
}

// ---------- fil d'Ariane, titre, menu sur petit écran ----------

function updateTitle() {
  const meta = viewMeta[state.currentView] || {};
  const org = state.status && state.status.organizationName;
  document.title = [meta.label, org || 'Signature Manager'].filter(Boolean).join(' — ');
}

function renderBreadcrumb(view, detail) {
  const nav = document.getElementById('breadcrumb');
  if (!nav) return;
  const meta = viewMeta[view] || { label: view };
  const items = [];
  const detailLabel = detail && meta.detail ? meta.detail(detail) : null;
  // Le menu indique déjà l'écran : le fil d'Ariane n'apparaît que pour un élément ouvert (« Modèles › Noël »).
  nav.hidden = !detailLabel;
  items.push(detailLabel ? h('a', { href: '#/' + view, text: meta.label }) : h('span', { 'aria-current': 'page', text: meta.label }));
  if (detailLabel) items.push(h('span', { 'aria-current': 'page', text: detailLabel }));
  const list = h('ol', {});
  items.forEach((item, i) => list.append(h('li', {}, i > 0 ? icon('chevron', { className: 'crumb-sep' }) : null, item)));
  nav.replaceChildren(list);
  updateTitle();
}

const narrowScreen = () => window.matchMedia('(max-width: 900px)').matches;

export function openSidebar() {
  const sidebar = document.getElementById('sidebar');
  if (!sidebar) return;
  document.body.classList.add('sidebar-open');
  document.getElementById('sidebar-backdrop').hidden = false;
  document.getElementById('menu-button').setAttribute('aria-expanded', 'true');
  document.querySelector('.main-col').setAttribute('inert', '');
  const current = sidebar.querySelector('.nav-item[aria-current="page"]') || sidebar.querySelector('.nav-item');
  if (current) current.focus();
}

export function closeSidebar(restoreFocus = true) {
  if (!document.body.classList.contains('sidebar-open')) return;
  document.body.classList.remove('sidebar-open');
  document.getElementById('sidebar-backdrop').hidden = true;
  document.getElementById('menu-button').setAttribute('aria-expanded', 'false');
  document.querySelector('.main-col').removeAttribute('inert');
  if (restoreFocus) document.getElementById('menu-button').focus();
}

export function initShell() {
  // Le menu de gauche ouvre un écran « à neuf » : les points de retour des liens contextuels sont oubliés.
  document.addEventListener('click', (e) => { if (e.target.closest && e.target.closest('.sidenav .nav-item')) writeSession(RETURN_KEY, null); }, true);
  const menu = document.getElementById('menu-button');
  if (menu) menu.addEventListener('click', () => (document.body.classList.contains('sidebar-open') ? closeSidebar() : openSidebar()));
  const closeButton = document.getElementById('sidebar-close');
  if (closeButton) closeButton.addEventListener('click', () => closeSidebar());
  const backdrop = document.getElementById('sidebar-backdrop');
  if (backdrop) backdrop.addEventListener('click', () => closeSidebar());
  document.addEventListener('keydown', (e) => { if (e.key === 'Escape' && document.body.classList.contains('sidebar-open')) closeSidebar(); });
  window.addEventListener('resize', () => { if (!narrowScreen()) closeSidebar(false); });
}

// ---------- garde « modifications non enregistrées » ----------

let leaveGuard = null;
let leaveSave = null;
// fn() renvoie un message si l'écran a des modifications non enregistrées, sinon rien. Remis à zéro à chaque changement
// d'écran. save (facultatif) : async () => ({ ok: true }) ou ({ ok: false, message }) — enregistre la saisie de l'écran ;
// en cas d'échec, l'écran garde la saisie et affiche lui-même l'erreur à côté du champ concerné.
export function setLeaveGuard(fn, { save } = {}) { leaveGuard = fn; leaveSave = save || null; }

// Message décrivant la saisie non enregistrée de l'écran courant, ou null.
export function pendingEdits() {
  const message = leaveGuard && leaveGuard();
  return message || null;
}

// Enregistre la saisie de l'écran courant. Renvoie { ok, message }.
export async function saveCurrentEdits() {
  if (!leaveSave) return { ok: false, message: 'Cet écran ne sait pas enregistrer tout seul : utilisez son bouton « Enregistrer ».' };
  try {
    const result = await leaveSave();
    if (result && result.ok === false) return { ok: false, message: result.message || 'L\'enregistrement a échoué.' };
    delete document.body.dataset.unsaved;
    return { ok: true };
  } catch (e) {
    return { ok: false, message: 'L\'enregistrement a échoué (' + (e && e.message ? e.message : 'erreur inconnue') + ').' };
  }
}

// Choix entre plusieurs actions. choices : [{ value, label, kind: 'primary' | 'danger' | '' }]. Renvoie la valeur choisie, '' si fermé.
export async function choiceDialog({ title, message, details, choices }) {
  let dialog;
  const buttons = choices.map((c, i) => h('button', {
    type: 'button', class: c.kind === 'danger' ? 'danger-solid' : c.kind || undefined, 'data-choice': c.value,
    autofocus: (c.kind === 'primary') || (i === 0 && !choices.some((x) => x.kind === 'primary')) || undefined,
    onclick: () => dialog.close(c.value), text: c.label,
  }));
  const opened = openDialog({ title, body: [...asParagraphs(message), details || null], actions: buttons });
  dialog = opened.dialog;
  return opened.result;
}

export async function canLeave() {
  const message = pendingEdits();
  if (!message) { leaveGuard = null; leaveSave = null; return true; }
  const choices = [{ value: 'stay', label: 'Rester sur la page' }, { value: 'leave', label: 'Quitter sans enregistrer', kind: 'danger' }];
  if (leaveSave) choices.push({ value: 'save', label: 'Enregistrer et continuer', kind: 'primary' });
  const choice = await choiceDialog({ title: 'Modifications non enregistrées', message, choices });
  if (choice === 'save') {
    const saved = await saveCurrentEdits();
    if (!saved.ok) { notify(saved.message, { kind: 'error' }); return false; }
  } else if (choice !== 'leave') {
    return false;
  }
  leaveGuard = null;
  leaveSave = null;
  delete document.body.dataset.unsaved;
  return true;
}

// ---------- sections de l'écran Paramètres (le chantier « console partagée » y ajoute « Administrateurs ») ----------

export const settingsSections = [];

// section : { id, title, description, order, placeholder, render: async (conteneur) => void }
export function registerSettingsSection(section) {
  const index = settingsSections.findIndex((s) => s.id === section.id);
  if (index >= 0 && section.placeholder) return; // un emplacement réservé ne remplace jamais la vraie section
  if (index >= 0) settingsSections.splice(index, 1, section); else settingsSections.push(section);
  settingsSections.sort((a, b) => (a.order || 0) - (b.order || 0));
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
