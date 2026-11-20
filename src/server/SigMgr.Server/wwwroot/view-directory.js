import {
  state, h, api, toast, notify, issuesList, personName, refreshStatus, navigate, FIELDS, icon, badge, previewFrame,
  contextLink, rememberReturn, routeHref, setLeaveGuard, confirmDialog, sidePanel, loading, frDateTime, pageHeader,
} from './core.js';
import { groupPicker } from './ui-annuaire-groups.js';
import { moreMenu } from './ui-annuaire-menu.js';

// ---------- vue : annuaire (chantiers annuaire-ad, UX Annuaire, puis « Simple d'abord ») ----------
// Liste (recherche + filtres dans un panneau, reflétés dans l'adresse) ; importer, Active Directory et exporter sont
// rangés dans le menu « ⋯ Plus » de l'en-tête. Fiche d'une personne (#/directory?personne=<id>) : identité, signature
// et sa raison, diffusion résumée en une ligne (détails dépliés d'office quand un poste est en retard ou signale un
// problème). Formulaire « Modifier » (&modifier=1, ?nouvelle=1) : champs courants d'abord, le reste replié.
// Import de fichier (#/directory/import) et Active Directory (#/directory/ad) : aperçu filtrable avant validation.
// Aucune donnée n'est insérée par innerHTML.

const KINDS = { User: 'Utilisateur', SharedMailbox: 'Boîte partagée', Service: 'Compte technique' };
const SOURCES = { Manual: 'Saisie dans la console', File: 'Importée d\'un fichier', ActiveDirectory: 'Active Directory' };
const SOURCE_FILTER = { console: 'Manual', fichier: 'File', ad: 'ActiveDirectory' };
const CHANGE_LABELS = { Added: 'Ajout', Updated: 'Modification', Disabled: 'Désactivation', Removed: 'Retrait' };
const CHANGE_ORDER = ['Disabled', 'Removed', 'Updated', 'Added'];
const EDIT_FIELDS = FIELDS.filter(([key]) => key !== 'email');
const FIELD_LABELS = Object.fromEntries(FIELDS);
// Champs du formulaire visibles d'emblée (les plus modifiés) ; les autres sont dans « Plus d'informations ».
const MAIN_FIELDS = ['displayName', 'givenName', 'surname', 'jobTitle', 'department', 'telephone', 'mobile'];
const PAGE = 100;

// replaceChildren qui ignore les éléments absents (null / undefined / false), comme h().
function fill(el, ...children) {
  el.replaceChildren(...children.flat().filter((c) => c !== null && c !== undefined && c !== false));
}

const fold = (t) => String(t === undefined || t === null ? '' : t).normalize('NFD').replace(/[̀-ͯ]/g, '').toLowerCase();
const plural = (n, one, many) => n.toLocaleString('fr-FR') + ' ' + (n > 1 ? many : one);
const kindLabel = (kind) => KINDS[kind] || KINDS.User;
const field = (p, key) => (p.fields && p.fields[key]) || '';

function isManaged(person, key) {
  return Boolean(person) && person.source === 'ActiveDirectory' && (person.managedFields || []).some((f) => f.toLowerCase() === key.toLowerCase());
}

function download(path) {
  const link = h('a', { href: path, download: '' });
  document.body.append(link);
  link.click();
  link.remove();
}

function downloadCsvTemplate() {
  const lines = [
    'Adresse e-mail;Prénom;Nom;Fonction;Service;Société;Téléphone;Mobile;Groupes;Type;Actif',
    'marie.durand@exemple.fr;Marie;Durand;Comptable;Finance;Exemple SA;+33 1 00 00 00 01;;Finance|Siège;Utilisateur;oui',
  ];
  const blob = new Blob(['﻿' + lines.join('\r\n') + '\r\n'], { type: 'text/csv;charset=utf-8' });
  const link = h('a', { href: URL.createObjectURL(blob), download: 'modele-annuaire.csv' });
  document.body.append(link);
  link.click();
  link.remove();
}

function groupsInDirectory() {
  return [...new Set(state.directory.flatMap((p) => p.groups || []))].sort((a, b) => a.localeCompare(b, 'fr'));
}

// Étiquettes d'exception d'une personne : seulement ce qui sort de l'ordinaire (désactivée, type particulier, AD).
function flags(p) {
  return [
    p.enabled === false ? badge('Désactivée', 'neutral') : null,
    p.kind && p.kind !== 'User' ? badge(kindLabel(p.kind), 'info') : null,
    p.source === 'ActiveDirectory' ? h('span', { class: 'pill dir-ad', title: 'Synchronisée depuis l\'Active Directory', text: 'AD' }) : null,
  ].filter(Boolean);
}

// « aujourd'hui à 10 h 42 », « hier à 9 h 05 », « mardi à 16 h 10 », « le 12/11/2026 à 8 h 00 ».
export function whenText(iso) {
  if (!iso) return '';
  const d = new Date(iso);
  const now = new Date();
  const time = d.getHours() + ' h ' + String(d.getMinutes()).padStart(2, '0');
  const day = (x) => new Date(x.getFullYear(), x.getMonth(), x.getDate()).getTime();
  const days = Math.round((day(now) - day(d)) / 86400000);
  if (days <= 0) return 'aujourd\'hui à ' + time;
  if (days === 1) return 'hier à ' + time;
  if (days < 7) return d.toLocaleDateString('fr-FR', { weekday: 'long' }) + ' à ' + time;
  return 'le ' + d.toLocaleDateString('fr-FR') + ' à ' + time;
}

function frDay(iso) {
  if (!iso) return '';
  const [y, m, d] = String(iso).split('-');
  return d + '/' + m + '/' + y;
}

// ---------- écran ----------

export async function renderDirectory(main, arg, params = new URLSearchParams()) {
  if (arg === 'import') { renderImport(main); return; }
  if (arg === 'ad') { await renderAd(main); return; }
  if (params.get('nouvelle')) { renderForm(main, null); return; }
  const id = params.get('personne');
  if (id) {
    const person = state.directory.find((p) => p.id === id);
    if (!person) {
      fill(main, pageHeader({ title: 'Personne introuvable', description: 'Cette fiche n\'existe plus dans l\'annuaire (supprimée ou adresse modifiée).' }),
        h('p', {}, h('a', { class: 'btn-link', href: '#/directory', text: 'Revenir à l\'annuaire' })));
      return;
    }
    if (params.get('modifier')) await renderForm(main, person);
    else await renderFiche(main, person);
    return;
  }
  renderPeople(main, params);
}

// En-tête de la liste : un titre, « Ajouter une personne » et « ⋯ Plus » (importer, Active Directory, exporter).
function listHeader() {
  const ads = state.directory.filter((p) => p.source === 'ActiveDirectory').length;
  const help = [
    'Les informations des signatures (nom, fonction, téléphones, groupes) viennent de l\'annuaire : saisies ici, importées d\'un fichier Excel ou synchronisées depuis l\'Active Directory (menu « Plus »).',
    'Cliquez sur un nom pour ouvrir sa fiche : sa signature, pourquoi cette personne la reçoit, et où en sont ses postes Outlook.',
  ];
  if (ads) help.push(plural(ads, 'personne est synchronisée', 'personnes sont synchronisées') + ' depuis l\'Active Directory (étiquette « AD »).');
  return pageHeader({
    title: 'Annuaire',
    help,
    actions: [
      h('a', { class: 'btn-link primary', id: 'dir-add', href: '#/directory?nouvelle=1' }, icon('plus'), h('span', { text: 'Ajouter une personne' })),
      moreMenu({
        id: 'dir-actions', label: 'Plus d\'actions : importer un fichier, Active Directory, exporter',
        items: [
          { id: 'dir-menu-import', label: 'Importer un fichier', href: '#/directory/import' },
          { id: 'dir-menu-ad', label: 'Active Directory', href: '#/directory/ad' },
          { id: 'dir-menu-export', label: 'Exporter (Excel)', onSelect: () => download('/api/directory/export') },
        ],
      }),
    ],
  });
}

// ---------- liste ----------

const FILTER_KEYS = ['type', 'etat', 'origine', 'groupe', 'signature'];
// Dernière liste affichée (recherche et filtres compris) : le lien « Annuaire » de la fiche y ramène.
let lastListHash = '#/directory';

function readFilters(params) {
  const f = { q: params.get('q') || '' };
  for (const k of FILTER_KEYS) f[k] = params.get(k) || '';
  return f;
}

function renderPeople(main, params) {
  const f = readFilters(params);
  lastListHash = location.hash || '#/directory';
  let planned = null; // id → signature prévue (chargée à part : calcul des affectations)
  let plannedFailed = false;
  let shown = PAGE;
  let sort = { key: 'name', dir: 1 };

  const writeUrl = () => {
    const p = {};
    if (f.q.trim()) p.q = f.q.trim();
    for (const k of FILTER_KEYS) if (f[k]) p[k] = f[k];
    lastListHash = routeHref('directory', undefined, p);
    history.replaceState(null, '', lastListHash);
  };

  const plannedOf = (p) => (planned ? planned.get(p.id) : null);
  const signatureText = (p) => {
    const s = plannedOf(p);
    if (!s) return '';
    return s.none ? 'Aucune' : s.templateName || '';
  };
  const matches = (p) => {
    const text = fold(f.q.trim());
    if (text) {
      const hay = fold([p.email, ...(p.aliases || []), ...(p.groups || []), ...Object.values(p.fields || {})].join(' '));
      if (!text.split(/\s+/).every((t) => hay.includes(t))) return false;
    }
    if (f.type && p.kind !== f.type) return false;
    if (f.etat === 'actives' && p.enabled === false) return false;
    if (f.etat === 'desactivees' && p.enabled !== false) return false;
    if (f.origine && (p.source || 'Manual') !== SOURCE_FILTER[f.origine]) return false;
    if (f.groupe && !(p.groups || []).includes(f.groupe)) return false;
    if (f.signature) {
      const s = plannedOf(p);
      if (!s) return planned === null; // pas encore calculé : on ne masque rien
      if (f.signature === 'aucune' ? !s.none : s.none || s.templateId !== f.signature) return false;
    }
    return true;
  };
  const sortValue = {
    name: (p) => fold(personName(p)),
    service: (p) => fold(field(p, 'department')),
    signature: (p) => fold(signatureText(p)),
  };

  const search = h('input', { type: 'search', class: 'dir-search', id: 'dir-search', placeholder: 'Rechercher un nom, une adresse, un service, un groupe…', 'aria-label': 'Rechercher dans l\'annuaire', value: f.q });
  const filterButton = h('button', { type: 'button', id: 'dir-filters', 'aria-haspopup': 'dialog' });
  const chips = h('div', { class: 'dir-active-filters', 'aria-label': 'Filtres actifs' });
  const count = h('p', { class: 'muted small-text dir-count', id: 'dir-count', 'aria-live': 'polite' });
  const tbody = h('tbody');
  const more = h('button', { type: 'button', class: 'dir-more', id: 'dir-more' });
  const headRow = h('tr');

  const activeFilters = () => FILTER_KEYS.filter((k) => f[k]);
  const filterLabel = (k) => {
    if (k === 'type') return 'Type : ' + kindLabel(f.type);
    if (k === 'etat') return f.etat === 'actives' ? 'Actives seulement' : 'Désactivées seulement';
    if (k === 'origine') return 'Origine : ' + SOURCES[SOURCE_FILTER[f.origine]];
    if (k === 'groupe') return 'Groupe : ' + f.groupe;
    if (k === 'signature') {
      if (f.signature === 'aucune') return 'Sans signature';
      const t = state.templates.find((x) => x.id === f.signature);
      return 'Signature : ' + (t ? t.name : f.signature);
    }
    return k;
  };
  const clearFilters = () => { for (const k of FILTER_KEYS) f[k] = ''; shown = PAGE; writeUrl(); draw(); };
  const clearAll = () => { f.q = ''; search.value = ''; clearFilters(); search.focus(); };

  function drawHead() {
    const col = (key, label) => {
      const active = sort.key === key;
      return h('th', { scope: 'col', 'aria-sort': active ? (sort.dir > 0 ? 'ascending' : 'descending') : 'none' },
        h('button', { type: 'button', class: 'sort-button', onclick: () => { sort = active ? { key, dir: -sort.dir } : { key, dir: 1 }; drawHead(); draw(); } },
          h('span', { text: label }), icon(active ? (sort.dir > 0 ? 'sort-asc' : 'sort-desc') : 'sort')));
    };
    fill(headRow, col('name', 'Personne'), col('service', 'Service'), col('signature', 'Signature prévue'));
  }

  function signatureCell(p) {
    const s = plannedOf(p);
    if (planned === null) return h('span', { class: 'muted', text: plannedFailed ? 'indisponible' : '…' });
    if (s && !s.none) return h('span', { text: s.templateName || s.templateId });
    // « désactivée » est déjà dit par l'étiquette à côté du nom : la raison n'est montrée que si elle apprend quelque chose.
    const reason = s && s.reason && s.reason !== 'désactivée' ? s.reason : '';
    return [h('span', { class: 'muted', text: 'Aucune' }), reason ? h('div', { class: 'muted small-text', text: reason }) : null];
  }

  function row(p) {
    const href = routeHref('directory', undefined, { personne: p.id });
    const link = contextLink({ href, text: personName(p), className: 'dir-name' });
    const at = p.email.indexOf('@');
    const tr = h('tr', { class: 'selectable' + (p.enabled === false ? ' dir-disabled' : '') },
      h('td', { class: 'dir-person' },
        h('div', { class: 'dir-name-line' }, link, ...flags(p)),
        h('div', { class: 'muted small-text dir-address' }, ...(at > 0 ? [p.email.slice(0, at), h('wbr'), p.email.slice(at)] : [p.email]))),
      h('td', {}, field(p, 'department') || h('span', { class: 'muted', text: '—' }),
        field(p, 'jobTitle') ? h('div', { class: 'muted small-text', text: field(p, 'jobTitle') }) : null),
      h('td', { class: 'dir-signature' }, signatureCell(p)));
    tr.addEventListener('click', (e) => { if (!e.target.closest('a, button')) link.click(); });
    return tr;
  }

  function draw() {
    const list = state.directory.filter(matches);
    const value = sortValue[sort.key];
    list.sort((a, b) => {
      const order = String(value(a)).localeCompare(String(value(b)), 'fr', { numeric: true });
      return order !== 0 ? order * sort.dir : fold(personName(a)).localeCompare(fold(personName(b)), 'fr');
    });
    const total = state.directory.length;
    count.textContent = list.length === total ? plural(total, 'personne', 'personnes') : plural(list.length, 'personne', 'personnes') + ' sur ' + total.toLocaleString('fr-FR');
    fill(tbody, ...list.slice(0, shown).map(row));
    if (list.length === 0) {
      tbody.append(h('tr', {}, h('td', { colspan: 3, class: 'dir-empty' }, total
        ? [h('p', { text: 'Aucune personne ne correspond à la recherche ou aux filtres.' }), h('button', { type: 'button', class: 'small', text: 'Tout afficher', onclick: clearAll })]
        : [h('p', { text: 'L\'annuaire est vide : ajoutez une personne ou importez un fichier.' }), h('a', { class: 'btn-link', href: '#/directory/import', text: 'Importer un fichier' })])));
    }
    more.hidden = list.length <= shown;
    more.textContent = 'Afficher ' + Math.min(PAGE, list.length - shown) + ' de plus (' + Math.min(shown, list.length) + ' affichées sur ' + list.length.toLocaleString('fr-FR') + ')';
    const n = activeFilters().length;
    fill(filterButton, icon('settings'), h('span', { text: 'Filtres' }), n ? h('span', { class: 'dir-filter-count', 'aria-hidden': 'true', text: String(n) }) : null);
    filterButton.setAttribute('aria-label', 'Filtres' + (n ? ' (' + n + ' actif' + (n > 1 ? 's' : '') + ')' : ''));
    fill(chips, ...activeFilters().map((k) => h('button', {
      type: 'button', class: 'chip dir-chip', 'aria-label': 'Retirer le filtre ' + filterLabel(k),
      onclick: () => { f[k] = ''; shown = PAGE; writeUrl(); draw(); },
    }, h('span', { text: filterLabel(k) }), icon('close'))),
    n > 1 ? h('button', { type: 'button', class: 'link-button small-text', text: 'Effacer les filtres', onclick: clearFilters }) : null);
    chips.hidden = n === 0;
  }

  let timer;
  search.addEventListener('input', () => {
    clearTimeout(timer);
    timer = setTimeout(() => { f.q = search.value; shown = PAGE; writeUrl(); draw(); }, 120);
  });
  more.addEventListener('click', () => { shown += PAGE; draw(); });
  filterButton.addEventListener('click', () => openFilters());

  function openFilters() {
    const select = (key, label, options, allLabel) => {
      const el = h('select', { id: 'dir-filter-' + key }, h('option', { value: '', text: allLabel }), options.map(([v, t]) => h('option', { value: v, text: t })));
      el.value = f[key];
      el.addEventListener('change', () => { f[key] = el.value; shown = PAGE; writeUrl(); draw(); result.textContent = countText(); });
      return h('div', { class: 'field' }, h('label', { for: el.id, text: label }), el);
    };
    const templates = new Map();
    let hasNone = false;
    if (planned) for (const s of planned.values()) { if (s.none) hasNone = true; else templates.set(s.templateId, s.templateName || s.templateId); }
    const countText = () => plural(state.directory.filter(matches).length, 'personne correspond', 'personnes correspondent') + '.';
    const result = h('p', { class: 'small-text', 'aria-live': 'polite', text: countText() });
    const panel = sidePanel({
      title: 'Filtres',
      body: [
        select('type', 'Type', Object.entries(KINDS), 'Tous les types'),
        select('etat', 'État', [['actives', 'Actives (reçoivent une signature)'], ['desactivees', 'Désactivées']], 'Actives et désactivées'),
        select('origine', 'Origine des données', Object.entries(SOURCE_FILTER).map(([k, v]) => [k, SOURCES[v]]), 'Toutes les origines'),
        select('groupe', 'Groupe', groupsInDirectory().map((g) => [g, g]), 'Tous les groupes'),
        select('signature', 'Signature prévue aujourd\'hui', [...[...templates].sort((a, b) => String(a[1]).localeCompare(String(b[1]), 'fr')), ...(hasNone ? [['aucune', 'Aucune signature']] : [])],
          planned ? 'Toutes les signatures' : 'Toutes (calcul en cours…)'),
        result,
      ],
      footer: [
        h('button', { type: 'button', text: 'Effacer les filtres', onclick: () => { clearFilters(); panel.close(); } }),
        h('button', { type: 'button', class: 'primary', text: 'Voir la liste', onclick: () => panel.close() }),
      ],
    });
  }

  drawHead();
  const panel = h('div', { class: 'dir-panel' },
    h('div', { class: 'dir-toolbar' }, h('div', { class: 'search-box dir-search-box' }, icon('search'), search), filterButton),
    h('div', { class: 'dir-list-status' }, count, chips),
    h('div', { class: 'table-wrap' }, h('table', { class: 'dir-table' }, h('thead', {}, headRow), tbody)),
    more);
  fill(main, listHeader(), panel);
  draw();

  // Signature prévue de chaque personne : calcul des affectations du jour, chargé après l'affichage de la liste.
  api('GET', '/api/directory/signatures').then((r) => {
    if (!panel.isConnected) return;
    if (!r.ok || !Array.isArray(r.data)) { plannedFailed = true; planned = null; draw(); return; }
    planned = new Map(r.data.map((s) => [s.personId, s]));
    draw();
  });
}

// ---------- fiche de consultation ----------

// Libellé du point de retour quand on quitte la fiche par un lien (« Retour : fiche de Camille Martin »).
let returnLabel = null;
function ficheLink({ href, text, className = 'date-link' }) {
  return h('a', { href, class: className, onclick: () => rememberReturn(href, returnLabel || undefined) }, h('span', { text }));
}

async function renderFiche(main, person) {
  const p = person;
  const name = personName(p);
  returnLabel = 'fiche de ' + name;
  const editHref = routeHref('directory', undefined, { personne: p.id, modifier: 1 });
  const items = [];
  if (!isManaged(p, 'enabled')) items.push({ id: 'dir-toggle', label: p.enabled === false ? 'Réactiver' : 'Désactiver…', onSelect: () => toggleEnabled(p) });
  if (p.source !== 'ActiveDirectory') items.push({ id: 'dir-delete', label: 'Supprimer…', danger: true, onSelect: () => removePerson(p) });
  const actions = [h('a', { class: 'btn-link primary', id: 'dir-edit', href: editHref }, h('span', { text: 'Modifier' }))];
  if (items.length) actions.push(moreMenu({ id: 'dir-person-actions', label: 'Plus d\'actions pour ' + name, items }));

  const signatureCard = h('section', { class: 'card stack dir-sheet-signature', 'aria-labelledby': 'dir-sig-title' },
    h('h2', { id: 'dir-sig-title', text: 'Sa signature aujourd\'hui' }), loading('Calcul de sa signature…'));

  // Diffusion : une ligne de conclusion ; « Détails » déplie prévu / publié / postes (ouverts d'office en cas d'écart).
  const diag = h('div', { class: 'dir-diag', id: 'dir-diag' });
  const postes = h('div', { class: 'stack', id: 'dir-postes' });
  const line = h('div', { class: 'dir-diffusion-line', id: 'dir-diffusion-line', 'aria-live': 'polite' });
  const toggleLabel = h('span', { text: 'Détails' });
  const toggle = h('button', { type: 'button', class: 'dir-details-toggle', id: 'dir-diffusion-toggle', 'aria-expanded': 'false', 'aria-controls': 'dir-diffusion-details' }, toggleLabel, icon('chevron'));
  const detailsBox = h('div', { class: 'stack dir-diffusion-details', id: 'dir-diffusion-details', hidden: true }, diag, postes);
  const setOpen = (open) => {
    detailsBox.hidden = !open;
    toggle.setAttribute('aria-expanded', String(open));
    toggleLabel.textContent = open ? 'Masquer les détails' : 'Détails';
  };
  let decided = false; // la personne a ouvert ou fermé les détails, ou ils ont déjà été ouverts d'office
  toggle.addEventListener('click', () => { decided = true; setOpen(detailsBox.hidden); });
  const diffusionCard = h('section', { class: 'card dir-sheet-diffusion', id: 'dir-diffusion', 'aria-labelledby': 'dir-diff-title' },
    h('div', { class: 'dir-diffusion-head' }, h('h2', { id: 'dir-diff-title', text: 'Diffusion' }), line, toggle),
    detailsBox);
  diag.retryPostes = () => loadPostes(p, postes, diag);
  diag.onUpdate = () => {
    const { tone, settled } = drawDiffusionLine(diag, line);
    diffusionCard.dataset.tone = tone;
    if (settled && tone === 'warning' && !decided) { decided = true; setOpen(true); }
  };

  fill(main,
    h('div', { class: 'page-head dir-sheet-head' },
      h('div', {},
        h('p', { class: 'muted small-text dir-sheet-kicker' }, h('a', { href: lastListHash, id: 'dir-back-list', title: 'Revenir à la liste (recherche et filtres conservés)', text: 'Annuaire' }), ' › Fiche'),
        h('h1', { text: name }),
        h('p', { class: 'dir-sheet-sub' }, h('span', { class: 'dir-sheet-mail', text: p.email }), ...flags(p))),
      h('div', { class: 'row page-actions' }, actions)),
    h('div', { class: 'dir-sheet' }, identityCard(p), signatureCard),
    diffusionCard);
  drawDiag(diag);

  // Deux lectures indépendantes : un échec de l'une n'empêche pas l'autre (jamais « aucun poste » sur une panne).
  const details = loadDetails(p, signatureCard, diag);
  loadPostes(p, postes, diag);
  await details;
}

// Identité compacte : les coordonnées utiles à la signature ; le reste (société, adresse, origine…) est replié.
function identityCard(p) {
  const item = (label, value) => (value ? [h('dt', { text: label }), h('dd', {}, value)] : []);
  const address = [field(p, 'street'), [field(p, 'postalCode'), field(p, 'city')].filter(Boolean).join(' '), field(p, 'country')].filter(Boolean).join(', ');
  const groups = (p.groups || []).length
    ? h('ul', { class: 'dir-groups' }, p.groups.map((g) => h('li', {}, ficheLink({ href: routeHref('directory', undefined, { groupe: g }), text: g, className: 'chip dir-group-link' }))))
    : h('span', { class: 'muted', text: 'Aucun groupe' });
  const origin = p.source === 'ActiveDirectory'
    ? 'Active Directory' + (p.syncedAtUtc ? ' — synchronisée ' + whenText(p.syncedAtUtc) : '')
    : SOURCES[p.source || 'Manual'];
  const managed = (p.managedFields || []).map((k) => FIELD_LABELS[k] || { email: 'adresse', aliases: 'alias', groups: 'groupes', enabled: 'état' }[k] || k);
  const custom = Object.entries(p.fields || {}).filter(([k]) => k.toLowerCase().startsWith('ext.'));
  return h('section', { class: 'card stack dir-sheet-identity', 'aria-labelledby': 'dir-id-title' },
    h('h2', { id: 'dir-id-title', text: 'Identité' }),
    h('dl', { class: 'dir-dl' },
      ...item('Fonction', field(p, 'jobTitle')),
      ...item('Service', field(p, 'department')),
      ...item('Téléphone', field(p, 'telephone')),
      ...item('Mobile', field(p, 'mobile') || h('span', { class: 'muted', text: 'non renseigné' })),
      ...item('Groupes', groups)),
    h('details', { class: 'dir-more-info', id: 'dir-more-info' },
      h('summary', { text: 'Plus d\'informations' }),
      h('dl', { class: 'dir-dl' },
        ...item('Société', field(p, 'company')),
        ...item('Bureau', field(p, 'office')),
        ...item('Adresse', address),
        ...item('Site web', field(p, 'website')),
        ...item('Autres adresses', (p.aliases || []).join(', ')),
        ...custom.flatMap(([k, v]) => item(k.slice(4), v)),
        ...item('Origine des données', h('span', {}, origin, managed.length ? h('span', { class: 'muted small-text dir-managed', text: ' · tenus par l\'Active Directory : ' + managed.join(', ') }) : null)))));
}

async function loadDetails(p, card, diag) {
  const heading = card.querySelector('h2');
  const r = await api('GET', '/api/directory/people/' + encodeURIComponent(p.id) + '/details');
  if (!r.ok || !r.data) {
    fill(card, heading, unavailable('Signature indisponible : la console n\'a pas pu calculer la signature de cette personne.', () => loadDetails(p, card, diag)));
    diag.dataset.details = 'failed';
    drawDiag(diag);
    return null;
  }
  const d = r.data;
  const parts = [heading];
  if (!d.canCompile) {
    parts.push(h('div', { class: 'error-box' }, h('p', { text: 'Les signatures ne peuvent pas être calculées tant que ces erreurs ne sont pas corrigées :' }), issuesList(d.issues)));
  } else if (d.previewHtml) {
    parts.push(h('div', { class: 'dir-preview' }, previewFrame(d.previewHtml, { personal: d.previewIsComplement ? personName(d.person || p) : null })));
  } else {
    parts.push(h('div', { class: 'dir-no-signature', text: 'Aucune signature pour cette adresse.' }));
  }
  parts.push(explanation(d.explanation, p));
  fill(card, ...parts);
  delete diag.dataset.details;
  diag.details = d;
  drawDiag(diag);
  return d;
}

// Phrase courte : pourquoi cette personne reçoit cette signature (modèle et affectation cliquables).
function explanation(e, p) {
  const box = h('div', { class: 'dir-explain', id: 'dir-explain' });
  if (!e) return box;
  const who = e.givenName || e.personName;
  const tLink = (rule) => ficheLink({ href: '#/templates/' + encodeURIComponent(rule.templateId), text: rule.templateName || rule.templateId, className: 'dir-explain-link' });
  const rLink = (rule) => ficheLink({ href: routeHref('rules', undefined, { regle: rule.id }), text: rule.name, className: 'dir-explain-link' });
  const names = (list) => list.flatMap((r, i) => [i ? (i === list.length - 1 ? ' et ' : ', ') : '', '« ', rLink(r), ' »']);
  const sentence = h('p', { class: 'dir-explain-main' });
  if (e.status === 'disabled') {
    sentence.append('Fiche désactivée dans l\'annuaire : ', e.personName, ' ne reçoit aucune signature.');
  } else if (e.status === 'none') {
    sentence.append('Aucune affectation ne concerne ', e.personName, ' aujourd\'hui : ajoutez une affectation « Tous les utilisateurs ».');
  } else if (e.status === 'nosignature') {
    sentence.append(e.personName, ' ne reçoit aucune signature : l\'affectation « ', rLink(e.rule), ' » ', reason(e, who), '.');
  } else {
    sentence.append(e.personName, ' reçoit la signature « ', tLink(e.rule), ' » ');
    if (e.rule.targetKind === 'Group') {
      sentence.append('car ', who, ' fait partie du groupe « ', e.group, ' » et que l\'affectation « ', rLink(e.rule), ' » de ce groupe ',
        ...(e.overridden.length ? ['est prioritaire sur ', ...names(e.overridden)] : ['s\'applique']), '.');
    } else if (e.rule.targetKind === 'User') {
      sentence.append('car l\'affectation « ', rLink(e.rule), ' » vise cette adresse nommément',
        ...(e.overridden.length ? [' et passe avant ', ...names(e.overridden)] : []), '.');
    } else {
      sentence.append('par l\'affectation par défaut « ', rLink(e.rule), ' » : aucune affectation plus prioritaire ne concerne ', who, '.');
    }
  }
  box.append(sentence);
  if (e.excludedBy && e.excludedBy.length) {
    box.append(h('p', { class: 'small-text muted' }, 'Exception : ', ...names(e.excludedBy), e.excludedBy.length > 1 ? ' ne s\'appliquent pas' : ' ne s\'applique pas', ' à cette personne.'));
  }
  const today = new Date().toISOString().slice(0, 10);
  for (const r of (e.notInPeriod || [])) {
    const future = r.validFrom && r.validFrom > today;
    box.append(h('p', { class: 'small-text dir-explain-period' }, icon('calendar'), ' ',
      future ? 'À venir : ' : 'Terminée : ', 'l\'affectation « ', rLink(r), ' »',
      r.templateName ? [' (signature « ', tLink(r), ' »)'] : '',
      future ? ' s\'appliquera ' : ' s\'appliquait ',
      r.validFrom && r.validUntil ? 'du ' + frDay(r.validFrom) + ' au ' + frDay(r.validUntil) + ' inclus' : r.validFrom ? 'à partir du ' + frDay(r.validFrom) : 'jusqu\'au ' + frDay(r.validUntil), '.'));
  }
  return box;

  function reason(ex, name) {
    if (ex.rule.targetKind === 'Group') return 'concerne le groupe « ' + ex.group + ' » dont ' + name + ' fait partie';
    if (ex.rule.targetKind === 'User') return 'vise cette adresse nommément';
    return 's\'applique à tout le monde';
  }
}

function unavailable(message, retry) {
  const button = h('button', { type: 'button', class: 'small', text: 'Réessayer' });
  button.addEventListener('click', async () => { button.disabled = true; await retry(); });
  return h('div', { class: 'unavailable-box', role: 'status' }, icon('alert'), h('p', { text: message }), button);
}

// Postes Outlook qui ont signalé une adresse de la personne (compte Outlook, ou compte associé dans « Postes »).
async function loadPostes(p, box, diag) {
  diag.agents = null;
  drawDiag(diag);
  fill(box, loading('Lecture des postes…'));
  const r = await api('GET', '/api/agents');
  if (!r.ok || !r.data || !Array.isArray(r.data.agents)) {
    // La ligne « Diffusion » affiche « Suivi indisponible » et « Réessayer » ; jamais « aucun poste ».
    diag.agents = 'failed';
    fill(box);
    drawDiag(diag);
    return;
  }
  const data = r.data;
  const mine = new Set([p.email, ...(p.aliases || [])].map((a) => a.toLowerCase()));
  const agents = data.agents.filter((a) => (a.accounts || []).some((x) => mine.has(String(x).toLowerCase()))
    || (a.persons || []).some((x) => mine.has(String(x).toLowerCase()))
    || (a.statuses || []).some((s) => s.appliedAddress && mine.has(String(s.appliedAddress).toLowerCase())));
  diag.agents = { list: agents, latest: data.latestVersion || 0, latestAt: data.latestPublishedAtUtc, staleHours: (data.settings && data.settings.staleHours) || 24 };
  if (!agents.length) {
    fill(box, h('div', { class: 'dir-no-postes', id: 'dir-no-postes' }, icon('info'),
      h('p', {}, h('strong', { text: 'Aucun poste n\'a encore remonté d\'information pour ' + [...mine].join(', ') + '.' }),
        ' L\'agent n\'est pas installé sur son PC, ou Outlook n\'y a pas encore été ouvert avec cette adresse. Voir ',
        ficheLink({ href: '#/agents', text: 'Postes Outlook' }), '.')));
    drawDiag(diag);
    return;
  }
  const latest = diag.agents.latest;
  fill(box, h('div', { class: 'table-wrap' }, h('table', { class: 'dir-postes-table' },
    h('thead', {}, h('tr', {}, ['Poste', 'Version appliquée', 'Dernier retour', 'État'].map((t) => h('th', { scope: 'col', text: t })))),
    h('tbody', {}, agents.map((a) => {
      const accounts = (a.accounts || []).filter((x) => mine.has(String(x).toLowerCase()) || (a.persons || []).length);
      const statuses = (a.statuses || []).filter((s) => mine.has(String(s.account).toLowerCase()) || (s.appliedAddress && mine.has(String(s.appliedAddress).toLowerCase())));
      const stale = (a.alerts || []).some((x) => x.kind === 'Stale');
      return h('tr', {},
        h('td', {}, ficheLink({ href: '#/agents/' + encodeURIComponent(a.agentId), text: a.machine, className: 'dir-name' }),
          h('div', { class: 'muted small-text', text: 'Session Windows : ' + a.user }),
          // Compte Outlook et ce que le poste en a dit à son dernier retour.
          statuses.length
            ? statuses.map((s) => h('div', { class: 'muted small-text dir-account', text: s.account + ' — ' + (ACCOUNT_STATES[s.status] ? ACCOUNT_STATES[s.status](s) : s.detail || s.status) }))
            : accounts.length ? h('div', { class: 'muted small-text dir-account', text: 'Compte Outlook : ' + accounts.join(', ') }) : null),
        h('td', {}, versionText(a.appliedVersion || 0, latest)),
        h('td', { class: stale ? 'dir-stale' : '' }, stale ? 'Aucun retour de ce poste depuis ' + whenText(a.lastSeenUtc) : 'Dernier retour ' + whenText(a.lastSeenUtc)),
        h('td', {}, (a.alerts || []).length ? h('span', { class: 'pill ' + (a.health === 'error' ? 'danger' : 'warning'), title: a.alerts.map((x) => x.message).join('\n'), text: a.alerts[0].message }) : badge('Aucune alerte', 'ok')));
    })))));
  drawDiag(diag);
}

// État d'un compte Outlook tel que le poste l'a signalé à son dernier retour.
const ACCOUNT_STATES = {
  Installed: (s) => 'signature « ' + (s.signatureName || '?') + ' » installée',
  NoSignature: () => 'aucune signature (affectation « aucune signature »)',
  Unknown: () => 'adresse pas encore reconnue par le poste à son dernier retour',
  Error: (s) => 'erreur sur le poste' + (s.detail ? ' : ' + s.detail : ''),
};

function versionText(applied, latest) {
  if (latest === 0) return h('span', { class: 'muted', text: applied ? 'Version ' + applied + ' (aucune publication en cours)' : 'Rien n\'a encore été publié' });
  if (!applied) return h('span', { class: 'dir-late', text: 'Aucune version signalée (la version ' + latest + ' est publiée)' });
  if (applied >= latest) return h('span', {}, 'Version ' + applied + ' ', badge('dernière publiée', 'ok'));
  return h('span', { class: 'dir-late' }, 'Version ' + applied + ' ', badge('en retard : la ' + latest + ' est publiée', 'warning'));
}

// Ligne de conclusion de la diffusion (toujours visible). Renvoie le ton (ok, info, neutral, warning, unavailable,
// loading) et si les deux lectures (signature et postes) sont terminées.
function drawDiffusionLine(diag, line) {
  const d = diag.details;
  const a = diag.agents;
  const detailsSettled = Boolean(d) || diag.dataset.details === 'failed';
  if (a === 'failed') {
    fill(line, unavailable('Suivi indisponible : la console n\'a pas pu lire l\'état des postes. Ce n\'est pas une absence de poste.', () => diag.retryPostes()));
    return { tone: 'unavailable', settled: detailsSettled };
  }
  if (!a || !detailsSettled) {
    fill(line, h('p', { class: 'dir-line muted', text: 'Vérification de la diffusion…' }));
    return { tone: 'loading', settled: false };
  }
  const primary = d ? ((d.addresses || []).find((x) => x.primary) || (d.addresses || [])[0]) : null;
  const parts = [];
  let tone = 'ok';
  const n = a.list.length;
  if (!a.latest) { parts.push('rien n\'a encore été publié'); tone = 'neutral'; }
  else if (!n) { parts.push('aucun poste Outlook n\'a encore signalé cette adresse'); tone = 'neutral'; }
  else {
    const late = a.list.filter((x) => (x.appliedVersion || 0) < a.latest).length;
    const troubled = a.list.filter((x) => (x.alerts || []).some((al) => al.kind !== 'Outdated')).length;
    if (late) {
      tone = 'warning';
      parts.push(n === 1 ? 'son poste Outlook n\'a pas encore la version ' + a.latest + ' publiée'
        : late + (late > 1 ? ' postes sur ' + n + ' n\'ont' : ' poste sur ' + n + ' n\'a') + ' pas encore la version ' + a.latest + ' publiée');
    } else {
      parts.push((n === 1 ? 'à jour sur son poste Outlook' : 'à jour sur ses ' + n + ' postes Outlook') + ' (version ' + a.latest + ')');
    }
    if (troubled) {
      tone = 'warning';
      parts.push(n === 1 ? 'ce poste signale un problème' : troubled > 1 ? troubled + ' postes signalent un problème' : 'un poste signale un problème');
    }
  }
  if (primary && primary.publication === 'pending') {
    parts.push('sa signature changera à la prochaine publication');
    if (tone === 'ok') tone = 'info';
  }
  const text = parts.join(' · ');
  fill(line, h('p', { class: 'dir-line ' + tone }, icon(tone === 'ok' ? 'ok' : tone === 'warning' ? 'alert' : 'info'),
    h('span', { text: text.charAt(0).toUpperCase() + text.slice(1) + '.' })));
  return { tone, settled: true };
}

// Trois éléments côte à côte (dans « Détails ») : prévu par la console, publié, signalé par les postes.
function drawDiag(diag) {
  const d = diag.details;
  const tile = (step, title, body, tone) => h('div', { class: 'dir-diag-tile ' + (tone || '') }, h('p', { class: 'dir-diag-step', text: step }), h('h3', { text: title }), body);
  const tiles = [];
  // 1. Affectation prévue aujourd'hui.
  if (diag.dataset.details === 'failed') tiles.push(tile('1', 'Affectation prévue', h('p', { class: 'muted', text: 'Indisponible.' }), 'neutral'));
  else if (!d) tiles.push(tile('1', 'Affectation prévue', h('p', { class: 'muted', text: 'Calcul…' })));
  else {
    const primary = (d.addresses || []).find((a) => a.primary) || (d.addresses || [])[0];
    const sig = primary && primary.planned;
    tiles.push(tile('1', 'Affectation prévue aujourd\'hui',
      h('p', {}, sig && !sig.none
        ? ['Signature « ', h('strong', { text: sig.templateName || sig.templateId }), ' »', h('span', { class: 'muted small-text', text: ' — affectation « ' + (sig.ruleName || '?') + ' »' + (sig.scheduled ? ', avec campagne programmée' : '') })]
        : 'Aucune signature' + (sig && sig.ruleName ? ' (affectation « ' + sig.ruleName + ' »)' : '')),
      sig && !sig.none ? 'ok' : 'neutral'));
    // 2. Dernière version publiée.
    const state2 = primary ? primary.publication : 'unknown';
    const pub = primary && primary.published;
    tiles.push(tile('2', d.lastPublishedVersion ? 'Version publiée n° ' + d.lastPublishedVersion : 'Version publiée',
      h('div', {},
        d.lastPublishedVersion ? h('p', {}, pub && !pub.none ? ['Signature « ', h('strong', { text: pub.templateName || pub.templateId }), ' »'] : 'Aucune signature pour cette adresse',
          d.lastPublishedAtUtc ? h('span', { class: 'muted small-text', text: ' — publiée ' + whenText(d.lastPublishedAtUtc) }) : null) : null,
        h('p', { class: 'small-text', id: 'dir-diag-publication' },
          state2 === 'same' ? badge('identique à la prévision', 'ok') : state2 === 'pending' ? badge('changera à la prochaine publication', 'warning') : state2 === 'never' ? badge('rien de publié', 'neutral') : null,
          ' ', primary ? primary.publicationDetail : '')),
      state2 === 'pending' ? 'warning' : state2 === 'same' ? 'ok' : 'neutral'));
  }
  // 3. Postes.
  const a = diag.agents;
  if (a === 'failed') tiles.push(tile('3', 'Postes Outlook', h('p', { class: 'muted', text: 'Suivi indisponible (lecture des postes en échec).' }), 'neutral'));
  else if (!a) tiles.push(tile('3', 'Postes Outlook', h('p', { class: 'muted', text: 'Lecture…' })));
  else if (!a.list.length) tiles.push(tile('3', 'Postes Outlook', h('p', { text: 'Aucun poste n\'a remonté d\'information pour cette adresse.' }), 'neutral'));
  else {
    const upToDate = a.latest > 0 ? a.list.filter((x) => (x.appliedVersion || 0) >= a.latest).length : 0;
    const lastSeen = a.list.map((x) => x.lastSeenUtc).sort().reverse()[0];
    tiles.push(tile('3', plural(a.list.length, 'poste connu', 'postes connus'),
      h('div', {},
        h('p', {}, a.latest > 0 ? 'Version ' + a.latest + ' signalée par ' + upToDate + ' sur ' + a.list.length : 'Rien de publié : aucun poste ne peut être à jour.'),
        h('p', { class: 'muted small-text', text: 'Dernier retour ' + whenText(lastSeen) + '.' })),
      a.latest > 0 && upToDate === a.list.length ? 'ok' : 'warning'));
  }
  fill(diag, ...tiles);
  if (diag.onUpdate) diag.onUpdate();
}

async function toggleEnabled(p) {
  const disabling = p.enabled !== false;
  if (disabling && !(await confirmDialog({
    title: 'Désactiver ' + personName(p) + ' ?',
    message: 'Cette personne ne recevra plus de signature à la prochaine publication. Sa fiche est conservée : vous pourrez la réactiver.',
    confirmLabel: 'Désactiver',
  }))) return;
  const payload = { email: p.email, kind: p.kind, enabled: !disabling, aliases: p.aliases, groups: p.groups, fields: p.fields };
  const r = await api('PUT', '/api/directory/people/' + encodeURIComponent(p.id), payload);
  if (!r.ok) { toast((r.data && r.data.message) || 'Modification impossible.', true); return; }
  toast(disabling ? personName(p) + ' ne recevra plus de signature après la prochaine publication.' : personName(p) + ' recevra de nouveau sa signature après la prochaine publication.');
  await refreshStatus();
  await navigate();
}

async function removePerson(p) {
  if (!(await confirmDialog({
    title: 'Supprimer ' + personName(p) + ' ?',
    message: 'La fiche sera retirée de l\'annuaire. Cette personne ne recevra plus de signature après la prochaine publication. Pour une absence temporaire, préférez « Désactiver ».',
    confirmLabel: 'Supprimer', danger: true,
  }))) return;
  const r = await api('DELETE', '/api/directory/people/' + encodeURIComponent(p.id));
  if (!r.ok) { toast((r.data && r.data.message) || 'Suppression impossible.', true); return; }
  toast(personName(p) + ' supprimée de l\'annuaire.');
  await refreshStatus();
  location.hash = '#/directory';
}

// ---------- formulaire « Modifier » / « Ajouter une personne » ----------

function splitList(text) {
  return text.split(/[\n,;|]/).map((s) => s.trim()).filter((s) => s.length > 0);
}

async function renderForm(main, person) {
  const isNew = !person;
  const p = person || { email: '', kind: 'User', enabled: true, aliases: [], groups: [], fields: {} };
  let managedAttributes = {};
  if (p.source === 'ActiveDirectory') {
    fill(main, loading());
    const r = await api('GET', '/api/directory/people/' + encodeURIComponent(p.id) + '/details');
    if (r.ok && r.data) managedAttributes = r.data.managedAttributes || {};
  }
  const where = (key) => 'À corriger dans l\'Active Directory' + (managedAttributes[key] ? ' (attribut « ' + managedAttributes[key] + ' »)' : '') + ', puis synchroniser.';
  const errors = new Map(); // champ → { el, error }

  const control = (key, label, el, help) => {
    if (!el.id) el.id = 'dir-' + key.replace(/[^a-z0-9]/gi, '-');
    const error = h('p', { class: 'field-error', id: el.id + '-erreur', role: 'alert', hidden: true });
    const managed = isManaged(p, key);
    const helpText = managed ? where(key) : help;
    const helpEl = helpText ? h('p', { class: 'field-help' + (managed ? ' dir-ad-help' : ''), id: el.id + '-aide', text: helpText }) : null;
    el.setAttribute('aria-describedby', [helpEl ? el.id + '-aide' : '', el.id + '-erreur'].filter(Boolean).join(' '));
    if (managed) { el.readOnly = true; el.classList.add('dir-readonly'); if (el.tagName === 'SELECT' || el.type === 'checkbox') el.disabled = true; }
    errors.set(key, { el, error });
    return h('div', { class: 'field' + (managed ? ' dir-managed-field' : '') },
      h('label', { for: el.id }, label, managed ? h('span', { class: 'dir-lock', title: 'Tenu par l\'Active Directory', text: 'AD' }) : null),
      el, helpEl, error);
  };

  const email = h('input', { type: 'email', id: 'dir-email', value: p.email, autocomplete: 'off', required: true });
  const kind = h('select', { id: 'dir-kind' }, Object.entries(KINDS).map(([v, t]) => h('option', { value: v, text: t })));
  kind.value = p.kind || 'User';
  const enabled = h('input', { type: 'checkbox', id: 'dir-enabled', checked: p.enabled !== false });
  const aliases = h('textarea', { id: 'dir-aliases', rows: 2, placeholder: 'une adresse par ligne' });
  aliases.value = (p.aliases || []).join('\n');
  const groups = groupPicker({ id: 'dir-groups', label: 'Groupes', selected: p.groups || [], available: groupsInDirectory(), disabled: isManaged(p, 'groups'),
    help: isManaged(p, 'groups') ? where('groups') : undefined, onChange: () => refreshDirty() });
  const fieldInputs = EDIT_FIELDS.map(([key, label]) => {
    const el = h('input', { type: 'text', id: 'dir-f-' + key, value: field(p, key) });
    return { key, el, wrap: control(key, label, el) };
  });
  const byKey = Object.fromEntries(fieldInputs.map((f) => [f.key, f]));
  const custom = Object.entries(p.fields || {}).filter(([k]) => k.toLowerCase().startsWith('ext.'));
  const customBox = h('div', { class: 'stack' });
  const addCustom = (name = '', value = '') => {
    const managed = Boolean(name) && isManaged(p, name);
    const row = h('div', { class: 'dir-custom' },
      h('input', { type: 'text', value: name.replace(/^ext\./i, ''), 'aria-label': 'Nom du champ personnalisé', placeholder: 'nom (ex. matricule)', disabled: managed, oninput: () => refreshDirty() }),
      h('input', { type: 'text', value, 'aria-label': 'Valeur du champ personnalisé', disabled: managed, oninput: () => refreshDirty() }),
      h('button', { type: 'button', class: 'small danger', text: 'Retirer', disabled: managed, onclick: () => { row.remove(); refreshDirty(); } }));
    customBox.append(row);
  };
  custom.forEach(([k, v]) => addCustom(k, v));

  const formError = h('div', { class: 'error-box', role: 'alert', id: 'dir-form-error', hidden: true });
  const payload = () => {
    const fields = {};
    for (const f of fieldInputs) fields[f.key] = f.el.value;
    for (const row of customBox.querySelectorAll('.dir-custom')) {
      const [n, v] = row.querySelectorAll('input');
      if (n.value.trim()) fields['ext.' + n.value.trim()] = v.value;
    }
    return { email: email.value, kind: kind.value, enabled: enabled.checked, aliases: splitList(aliases.value), groups: groups.value, fields };
  };
  const initial = JSON.stringify(payload());
  const isDirty = () => JSON.stringify(payload()) !== initial;
  const saveButton = h('button', { type: 'button', class: 'primary', id: 'dir-save', text: isNew ? 'Ajouter la personne' : 'Enregistrer' });
  const state1 = h('span', { class: 'save-state', 'aria-live': 'polite' });
  function refreshDirty() {
    const dirty = isDirty();
    fill(state1, dirty ? badge('Modifications non enregistrées', 'warning') : null);
    if (dirty) document.body.dataset.unsaved = '1'; else delete document.body.dataset.unsaved;
  }

  const clearErrors = () => {
    formError.hidden = true;
    for (const { el, error } of errors.values()) { error.hidden = true; el.removeAttribute('aria-invalid'); }
    groups.setError(null);
  };
  // Une erreur sur un champ replié (« Plus d'informations ») déplie d'abord la section.
  const reveal = (el) => { const box = el.closest('details'); if (box) box.open = true; };
  const showError = (message, key) => {
    const target = key ? errors.get(key) : null;
    if (key === 'groups') { groups.setError(message); groups.focusInput(); return; }
    if (target) { reveal(target.el); target.error.textContent = message; target.error.hidden = false; target.el.setAttribute('aria-invalid', 'true'); target.el.focus(); return; }
    fill(formError, h('p', { text: message }));
    formError.hidden = false;
    formError.scrollIntoView({ block: 'center' });
  };

  // Enregistre ; en cas d'échec, la saisie reste à l'écran et l'erreur s'affiche à côté du champ. Renvoie { ok, message }.
  async function save() {
    clearErrors();
    saveButton.disabled = true;
    const r = isNew ? await api('POST', '/api/directory/people', payload())
      : await api('PUT', '/api/directory/people/' + encodeURIComponent(p.id), payload());
    saveButton.disabled = false;
    if (!r.ok) {
      const message = (r.data && r.data.message) || 'Enregistrement impossible.';
      showError(message, r.data && r.data.field);
      return { ok: false, message: 'Fiche de ' + (isNew ? 'la nouvelle personne' : personName(p)) + ' non enregistrée : ' + message };
    }
    delete document.body.dataset.unsaved;
    setLeaveGuard(null);
    toast(isNew ? 'Personne ajoutée. Publiez pour que sa signature arrive dans Outlook.' : 'Modifications enregistrées. Publiez pour les envoyer aux postes.');
    await refreshStatus();
    return { ok: true, id: r.data && r.data.id };
  }
  saveButton.addEventListener('click', async () => {
    const result = await save();
    if (result.ok) location.hash = routeHref('directory', undefined, { personne: result.id || p.id });
  });
  setLeaveGuard(() => (isDirty() ? (isNew ? 'La nouvelle fiche n\'est pas enregistrée.' : 'Les informations de ' + personName(p) + ' ne sont pas enregistrées.') : null), { save });

  const enabledField = h('div', { class: 'field dir-enabled-field' },
    h('label', { class: 'check', for: 'dir-enabled' }, enabled, 'Reçoit une signature (fiche active)', isManaged(p, 'enabled') ? h('span', { class: 'dir-lock', text: 'AD' }) : null),
    isManaged(p, 'enabled') ? h('p', { class: 'field-help dir-ad-help', text: where('enabled') }) : null);
  // Le reste des informations, replié : rarement modifié (adresse postale, société, alias, type, champs personnalisés).
  const moreBox = h('details', { class: 'dir-form-more', id: 'dir-form-more' },
    h('summary', {}, 'Plus d\'informations', h('span', { class: 'muted dir-summary-hint', text: ' — société, adresse postale, site web, alias, type, champs personnalisés' })),
    h('div', { class: 'stack dir-form-more-body' },
      h('div', { class: 'grid-fields' }, EDIT_FIELDS.filter(([k]) => !MAIN_FIELDS.includes(k)).map(([k]) => byKey[k].wrap)),
      h('div', { class: 'grid-fields' }, control('aliases', 'Autres adresses (alias)', aliases), control('kind', 'Type', kind), enabledField),
      h('div', { class: 'stack dir-custom-fields' },
        h('h3', { text: 'Champs personnalisés' }),
        h('p', { class: 'muted small-text', text: 'Utilisables dans les modèles avec {{ext.nom}}.' }), customBox,
        h('button', { type: 'button', class: 'small', text: 'Ajouter un champ', onclick: () => { addCustom(); refreshDirty(); } }))));

  const cancelHref = isNew ? '#/directory' : routeHref('directory', undefined, { personne: p.id });
  const form = h('form', { class: 'stack dir-form', novalidate: true, onsubmit: (e) => e.preventDefault(), oninput: () => refreshDirty(), onchange: () => refreshDirty() },
    p.source === 'ActiveDirectory' ? h('p', { class: 'dir-ad-note' }, h('span', { class: 'dir-lock', text: 'AD' }), ' Les champs marqués « AD » viennent de l\'Active Directory : ils se corrigent là-bas.') : null,
    formError,
    h('section', { class: 'card stack', 'aria-label': 'Informations de la signature' },
      h('div', { class: 'grid-fields dir-main-fields' }, control('email', 'Adresse e-mail', email), MAIN_FIELDS.map((k) => byKey[k].wrap)),
      groups,
      moreBox),
    h('div', { class: 'save-bar dir-save-bar' }, state1, h('div', { class: 'row' }, h('a', { class: 'btn-link', href: cancelHref, text: 'Annuler' }), saveButton)));
  if (isManaged(p, 'enabled')) enabled.disabled = true;
  if (isManaged(p, 'email')) email.readOnly = true;

  fill(main,
    h('div', { class: 'page-head' }, h('div', {},
      h('p', { class: 'muted small-text dir-sheet-kicker' }, h('a', { href: lastListHash, text: 'Annuaire' }), isNew ? ' › Nouvelle personne' : [' › ', h('a', { href: cancelHref, text: personName(p) }), ' › Modifier']),
      h('h1', { text: isNew ? 'Ajouter une personne' : 'Modifier les informations de ' + personName(p) }))),
    form);
  refreshDirty();
  // Après la navigation (qui place le focus sur la zone principale) : premier champ à saisir.
  const first = isNew ? email : (fieldInputs.find((f) => !f.el.readOnly && MAIN_FIELDS.includes(f.key)) || { el: email }).el;
  setTimeout(() => { if (first.isConnected && !form.contains(document.activeElement)) first.focus(); }, 0);
}

// ---------- aperçu des changements (fichier ou Active Directory) ----------

function describeChange(c) {
  if (c.kind === 'Added') return 'Nouvelle personne';
  if (c.kind === 'Removed') return 'Absente du fichier : retirée de l\'annuaire';
  if (c.kind === 'Disabled' && !(c.fields || []).length) return 'Ne reçoit plus de signature (désactivée)';
  return (c.fields || []).map((f) => f.label + ' : ' + (f.before || '(vide)') + ' → ' + (f.after || '(vide)')).join(' ; ');
}

// Compteurs cliquables (seulement les catégories non vides), liste nom par nom, puis « Valider ces changements ».
// onApplied : après validation ; onCancel : après « Annuler » (rien n'est modifié).
function renderChanges(preview, onApplied, onCancel) {
  const box = h('div', { class: 'stack dir-review' });
  const issues = (preview.errors || []).map((e) => ({ where: 'Ligne ' + e.line, message: e.message, kind: 'error' }))
    .concat((preview.warnings || []).map((w) => ({ where: w.subject, message: w.message, kind: 'warning' })));
  const counts = { Added: preview.added || 0, Updated: preview.updated || 0, Disabled: preview.disabled || 0, Removed: preview.removed || 0 };
  const total = preview.total || 0;
  // Changements chargés par catégorie (les premiers arrivent avec l'aperçu ; la suite se charge à la demande).
  const loaded = { Added: [], Updated: [], Disabled: [], Removed: [] };
  for (const c of preview.changes || []) if (loaded[c.kind]) loaded[c.kind].push(c);
  let selected = 'all';
  let query = '';
  let shown = PAGE;

  const facts = [
    preview.unchanged ? plural(preview.unchanged, 'personne inchangée', 'personnes inchangées') : null,
    (preview.ignoredColumns || []).length ? 'Colonnes ignorées : ' + preview.ignoredColumns.join(', ') : null,
  ].filter(Boolean);
  if (!total && !issues.length) {
    box.append(h('p', { class: 'ok-box', text: 'Aucun changement : l\'annuaire est déjà à jour.' }), facts.length ? h('p', { class: 'muted small-text', text: facts.join(' · ') + '.' }) : null);
    return box;
  }

  const filters = [
    ['all', 'Tous les changements', total, ''],
    ['Disabled', 'Désactivations', counts.Disabled, 'disabled'],
    ['Removed', 'Retraits', counts.Removed, 'removed'],
    ['Updated', 'Modifications', counts.Updated, 'updated'],
    ['Added', 'Ajouts', counts.Added, 'added'],
    ['issues', 'Lignes en erreur ou laissées de côté', issues.length, 'issues'],
  ].filter(([key, , n]) => key === 'all' || n > 0);
  const bar = h('div', { class: 'dir-review-filters', role: 'group', 'aria-label': 'Afficher' });
  const list = h('div', { class: 'stack' });
  // Recherche seulement quand la liste est longue (sinon tout se lit d'un coup d'œil).
  const searchable = total + issues.length > 20;
  const search = h('input', { type: 'search', class: 'dir-search', id: 'dir-review-search', placeholder: 'Rechercher un nom ou une adresse dans ces changements…', 'aria-label': 'Rechercher dans les changements' });
  search.addEventListener('input', () => { query = search.value; shown = PAGE; drawList(); });

  function drawBar() {
    fill(bar, ...filters.map(([key, label, n, cls]) => h('button', {
      type: 'button', class: 'dir-counter ' + cls + (selected === key ? ' selected' : ''), 'aria-pressed': String(selected === key), 'data-kind': key,
      onclick: () => { selected = key; shown = PAGE; drawBar(); drawList(); },
    }, h('strong', { text: n.toLocaleString('fr-FR') }), h('span', { text: label }))));
  }

  async function loadMore(kind) {
    const r = await api('GET', '/api/directory/changes/' + encodeURIComponent(preview.token) + '?kind=' + kind + '&offset=' + loaded[kind].length);
    if (!r.ok) { toast((r.data && r.data.message) || 'Suite indisponible : relancez l\'aperçu.', true); return; }
    loaded[kind].push(...(r.data.changes || []));
    drawList();
  }

  function drawList() {
    const q = fold(query.trim());
    if (selected === 'issues') {
      const rows = issues.filter((i) => !q || fold(i.where + ' ' + i.message).includes(q));
      fill(list, rows.length ? h('div', { class: 'table-wrap dir-changes' }, h('table', {},
        h('thead', {}, h('tr', {}, ['Ligne ou personne', 'Raison'].map((t) => h('th', { scope: 'col', text: t })))),
        h('tbody', {}, rows.map((i) => h('tr', {}, h('td', {}, h('span', { class: 'pill ' + (i.kind === 'error' ? 'danger' : 'warning'), text: i.kind === 'error' ? 'Erreur' : 'Remarque' }), ' ', i.where), h('td', { text: i.message }))))))
        : h('p', { class: 'muted', text: 'Aucune ligne ne correspond à cette recherche.' }),
      h('p', { class: 'muted small-text', text: 'Ces lignes sont laissées de côté : le reste peut être validé. Corrigez le fichier puis relancez l\'aperçu pour les reprendre.' }));
      return;
    }
    const kinds = selected === 'all' ? CHANGE_ORDER : [selected];
    const rows = kinds.flatMap((k) => loaded[k]).filter((c) => !q || fold(c.displayName + ' ' + c.email).includes(q));
    const missing = kinds.filter((k) => loaded[k].length < counts[k]);
    fill(list,
      rows.length ? h('div', { class: 'table-wrap dir-changes' }, h('table', {},
        h('thead', {}, h('tr', {}, ['Changement', 'Personne', 'Détail'].map((t) => h('th', { scope: 'col', text: t })))),
        h('tbody', {}, rows.slice(0, shown).map((c) => h('tr', {},
          h('td', {}, h('span', { class: 'pill dir-change-' + c.kind.toLowerCase(), text: CHANGE_LABELS[c.kind] || c.kind })),
          h('td', {}, h('strong', { text: c.displayName }), h('div', { class: 'muted small-text', text: c.email })),
          h('td', { text: describeChange(c) }))))))
        : h('p', { class: 'muted', text: q ? 'Aucun changement ne correspond à cette recherche.' : 'Aucun changement dans cette catégorie.' }),
      rows.length > shown ? h('button', { type: 'button', class: 'dir-more', text: 'Afficher ' + Math.min(PAGE, rows.length - shown) + ' de plus (' + shown + ' affichés sur ' + rows.length + ')', onclick: () => { shown += PAGE; drawList(); } }) : null,
      ...missing.map((k) => h('button', { type: 'button', class: 'small', text: 'Charger la suite des ' + CHANGE_LABELS[k].toLowerCase() + 's (' + loaded[k].length + ' sur ' + counts[k] + ')', onclick: () => loadMore(k) })));
  }

  if (issues.length && !preview.token) {
    // Aucun changement mais des lignes refusées : les montrer.
    selected = 'issues';
  }
  drawBar();
  box.append(bar);
  if (facts.length) box.append(h('p', { class: 'muted small-text dir-review-facts', text: facts.join(' · ') + '.' }));
  if (counts.Disabled + counts.Removed > 0) {
    box.append(h('div', { class: 'warning-box dir-review-loss' }, icon('alert'), h('p', {},
      h('strong', { text: plural(counts.Disabled + counts.Removed, 'personne ne recevra plus', 'personnes ne recevront plus') + ' de signature' }),
      ' après validation puis publication. ',
      h('button', { type: 'button', class: 'link-button', text: 'Voir ' + (counts.Disabled + counts.Removed > 1 ? 'les ' + (counts.Disabled + counts.Removed) : 'cette personne'),
        onclick: () => { selected = counts.Disabled ? 'Disabled' : 'Removed'; shown = PAGE; drawBar(); drawList(); list.scrollIntoView({ block: 'start' }); } }))));
  }
  if (searchable) box.append(search);
  box.append(list);
  drawList();

  if (!preview.token) return box;

  const confirm = h('input', { type: 'checkbox', id: 'dir-confirm' });
  if (preview.requiresConfirmation) {
    box.append(h('div', { class: 'warning-box stack' }, h('p', { text: preview.confirmationMessage || 'Changement important.' }),
      h('label', { class: 'check', for: 'dir-confirm' }, confirm, 'J\'ai vérifié la liste : appliquer quand même')));
  }
  const apply = h('button', { type: 'button', class: 'primary', id: 'dir-apply', text: 'Valider ces changements' });
  const cancel = h('button', { type: 'button', text: 'Annuler', onclick: () => { fill(box, h('p', { class: 'muted', text: 'Aperçu annulé : rien n\'a été modifié.' })); if (onCancel) onCancel(); } });
  apply.addEventListener('click', async () => {
    if (preview.requiresConfirmation && !confirm.checked) { notify('Cochez la case de confirmation pour appliquer ces changements.', { kind: 'error' }); confirm.focus(); return; }
    apply.disabled = true;
    const r = await api('POST', '/api/directory/changes/apply', { token: preview.token, confirm: confirm.checked });
    apply.disabled = false;
    if (!r.ok) { notify((r.data && r.data.message) || 'Application impossible.', { kind: 'error' }); return; }
    toast('Annuaire mis à jour. Publiez pour envoyer les signatures aux postes.');
    await refreshStatus();
    await onApplied();
  });
  box.append(h('div', { class: 'row dir-apply-row' }, apply, cancel, h('span', { class: 'muted small-text', text: 'Rien n\'est modifié tant que vous n\'avez pas validé.' })));
  return box;
}

// ---------- importer un fichier (#/directory/import) ----------

function renderImport(main) {
  const result = h('div', { class: 'stack', id: 'dir-import-result', 'aria-live': 'polite' });
  const fileInput = h('input', { type: 'file', id: 'dir-file', accept: '.csv,text/csv' });
  const mode = (value, title, text, checked) => h('label', { class: 'scenario' },
    h('input', { type: 'radio', name: 'dir-mode', value, checked }), h('span', {}, h('strong', { text: title }), h('span', { class: 'muted', text })));
  const modes = h('div', { class: 'scenarios', role: 'radiogroup', 'aria-label': 'Mode d\'import' },
    mode('merge', 'Ajouter et mettre à jour', 'Les personnes absentes du fichier sont conservées. Seules les colonnes du fichier sont modifiées.', true),
    mode('replace', 'Remplacer l\'annuaire', 'Les personnes absentes du fichier sont retirées (sauf celles de l\'Active Directory).', false));
  // Le mode d'import est replié (« Plus d'options ») ; le résumé rappelle le mode choisi.
  const modeHint = h('span', { class: 'muted dir-summary-hint' });
  const chosenMode = () => (modes.querySelector('input[name="dir-mode"]:checked') || { value: 'merge' }).value;
  const drawModeHint = () => { modeHint.textContent = ' — mode : ' + (chosenMode() === 'replace' ? 'remplacer l\'annuaire' : 'ajouter et mettre à jour'); };
  modes.addEventListener('change', drawModeHint);
  drawModeHint();
  const options = h('details', { class: 'dir-import-options', id: 'dir-import-options' }, h('summary', {}, 'Plus d\'options', modeHint), modes);

  const previewButton = h('button', { type: 'button', class: 'primary', id: 'dir-preview', text: 'Voir les changements' });
  previewButton.addEventListener('click', async () => {
    const file = fileInput.files && fileInput.files[0];
    if (!file) { toast('Choisissez d\'abord un fichier.', true); fileInput.focus(); return; }
    previewButton.disabled = true;
    const r = await api('POST', '/api/directory/import/preview?mode=' + chosenMode(), await file.arrayBuffer(), true);
    previewButton.disabled = false;
    const data = r.data || {};
    if (!r.ok) {
      const errors = (data.errors || []).map((e) => ({ severity: 'Error', location: 'Ligne ' + e.line, message: e.message }));
      fill(result, h('section', { class: 'card stack' }, h('h2', { text: 'Fichier refusé' }), issuesList(errors.length ? errors : [{ severity: 'Error', message: 'Fichier illisible.' }])));
      return;
    }
    // Une seule action principale : une fois l'aperçu affiché, c'est « Valider ces changements ».
    if (data.token) previewButton.classList.remove('primary');
    fill(result, h('section', { class: 'card stack dir-result' }, h('h2', { text: 'Changements trouvés dans ' + file.name }),
      renderChanges(data, async () => { location.hash = '#/directory'; await navigate(); }, () => previewButton.classList.add('primary'))));
  });

  fill(main,
    pageHeader({
      title: 'Importer un fichier',
      description: 'Un fichier Excel au format CSV, une ligne par personne.',
      help: [
        'Dans Excel : « Enregistrer sous » puis « CSV UTF-8 » ou « CSV (séparateur : point-virgule) ». La colonne « Adresse e-mail » est obligatoire ; les autres colonnes reconnues (Prénom, Nom, Fonction, Service, Téléphone, Groupes…) mettent à jour les fiches.',
        h('p', {}, 'Pour partir de l\'annuaire actuel : ', h('button', { type: 'button', class: 'link-button', text: 'exportez-le', onclick: () => download('/api/directory/export') }), ', modifiez-le dans Excel, puis importez-le.'),
        'Rien n\'est modifié avant votre validation : « Voir les changements » montre chaque ajout, modification ou désactivation, nom par nom. Par défaut, les personnes absentes du fichier sont conservées (« Plus d\'options » pour remplacer tout l\'annuaire).',
      ],
    }),
    h('div', { class: 'dir-panel' },
      h('section', { class: 'card stack dir-import' },
        h('div', { class: 'field' }, h('label', { for: 'dir-file', text: 'Fichier à importer' }), fileInput,
          h('p', { class: 'field-help' }, 'Pas encore de fichier ? ', h('button', { type: 'button', class: 'link-button', id: 'dir-csv-example', text: 'Télécharger un fichier exemple', onclick: downloadCsvTemplate }))),
        options,
        h('div', { class: 'row' }, previewButton)),
      result));
}

// ---------- Active Directory (#/directory/ad) ----------

const SECURITY = { Ldaps: 'LDAPS — connexion chiffrée (port 636, recommandé)', StartTls: 'StartTLS — chiffrement négocié (port 389)', None: 'Sans TLS (Windows : Kerberos signé et chiffré)' };
const INTERVALS = { 0: 'Manuelle uniquement', 1: 'Toutes les heures', 2: 'Toutes les 2 heures', 4: 'Toutes les 4 heures', 6: 'Toutes les 6 heures', 12: 'Toutes les 12 heures', 24: 'Une fois par jour' };
const OUTCOMES = { 'appliquée': 'ok', 'aucun changement': 'neutral', 'aperçu': 'neutral', 'non appliquée': 'warning', erreur: 'danger' };
// Réglages dépliés ou repliés : conservé quand l'écran se redessine après « Enregistrer » (pas d'une visite à l'autre).
let adSettingsOpen = null;

function changesText(e) {
  const parts = [[e.added, 'ajout', 'ajouts'], [e.updated, 'modification', 'modifications'], [e.disabled, 'désactivation', 'désactivations']]
    .filter(([n]) => n > 0).map(([n, one, many]) => plural(n, one, many));
  return parts.length ? parts.join(', ') : 'aucun';
}

async function renderAd(main, { redraw = false } = {}) {
  if (!redraw) adSettingsOpen = null;
  const r = await api('GET', '/api/directory/ad');
  const ad = r.data || {};
  const s = ad.settings || {};
  const fieldBox = (id, label, el, help) => h('div', { class: 'field' }, h('label', { for: id, text: label }), el, help ? h('p', { class: 'field-help', text: help }) : null);
  const text = (id, value, extra = {}) => h('input', { type: 'text', id, value: value == null ? '' : String(value), autocomplete: 'off', spellcheck: 'false', ...extra });
  const choice = (id, options, value) => h('select', { id }, Object.entries(options).map(([v, t]) => h('option', { value: v, text: t, selected: String(value) === v })));

  const enabled = h('input', { type: 'checkbox', id: 'ad-enabled', checked: !!s.enabled });
  const flavor = choice('ad-flavor', { ActiveDirectory: 'Active Directory (Microsoft)', OpenLdap: 'Autre annuaire LDAP (OpenLDAP…)' }, s.flavor || 'ActiveDirectory');
  const server = text('ad-server', s.server, { placeholder: 'dc1.exemple.fr' });
  const port = h('input', { type: 'number', id: 'ad-port', min: 1, max: 65535, value: String(s.port || 636) });
  const security = choice('ad-security', SECURITY, s.security || 'Ldaps');
  const auth = choice('ad-auth', { Account: 'Compte de lecture (identifiant et mot de passe)', Windows: 'Compte Windows du service (sans mot de passe)' }, s.auth || 'Account');
  if (!ad.windowsAuthAvailable) auth.querySelector('option[value="Windows"]').disabled = true;
  const bindUser = text('ad-user', s.bindUser, { placeholder: 'lecture-signatures@exemple.fr' });
  const password = h('input', { type: 'password', id: 'ad-password', autocomplete: 'new-password', placeholder: ad.adPasswordSet ? 'Enregistré — laisser vide pour le conserver' : 'Mot de passe du compte de lecture' });
  const baseDn = text('ad-base', s.baseDn, { placeholder: 'DC=exemple,DC=fr' });
  const ous = h('textarea', { id: 'ad-ous', rows: 2, placeholder: 'OU=Personnel,DC=exemple,DC=fr' });
  ous.value = (s.userOus || []).join('\n');
  const groupBase = text('ad-group-base', s.groupBaseDn, { placeholder: 'vide = toute la racine' });
  const requiredGroup = text('ad-group', s.requiredGroup, { placeholder: 'vide = tout le monde (ex. Signatures)' });
  const extraFilter = text('ad-filter', s.extraFilter, { placeholder: '(company=Exemple SA)' });
  const ignoreDisabled = h('input', { type: 'checkbox', id: 'ad-ignore-disabled', checked: s.ignoreDisabledAccounts !== false });
  const interval = choice('ad-interval', INTERVALS, s.syncIntervalHours || 0);
  const pin = text('ad-pin', s.trustedCertificateSha256, { placeholder: 'facultatif — 64 caractères' });
  const mailAttr = text('ad-mail-attr', s.mailAttribute || 'mail');
  const aliasAttr = text('ad-alias-attr', s.aliasAttribute == null ? 'proxyAddresses' : s.aliasAttribute);
  const idAttr = text('ad-id-attr', s.idAttribute || 'objectGUID');
  const mapping = s.mapping || (ad.defaults && ad.defaults.activeDirectory.mapping) || {};
  const mapInputs = EDIT_FIELDS.map(([key, label]) => ({ key, label, el: text('ad-map-' + key, mapping[key] || '', { 'aria-label': 'Attribut LDAP pour ' + label }) }));

  flavor.addEventListener('change', () => {
    const d = ad.defaults && (flavor.value === 'OpenLdap' ? ad.defaults.openLdap : ad.defaults.activeDirectory);
    if (!d) return;
    for (const m of mapInputs) m.el.value = d.mapping[m.key] || '';
    mailAttr.value = d.mailAttribute; aliasAttr.value = d.aliasAttribute; idAttr.value = d.idAttribute;
  });
  security.addEventListener('change', () => { port.value = security.value === 'Ldaps' ? '636' : '389'; });
  const syncAuth = () => { const w = auth.value === 'Windows'; bindUser.disabled = w; password.disabled = w; };
  auth.addEventListener('change', syncAuth);
  syncAuth();

  const collect = () => {
    const map = {};
    for (const m of mapInputs) map[m.key] = m.el.value.trim();
    return {
      enabled: enabled.checked, flavor: flavor.value, server: server.value.trim(), port: Number(port.value) || 0,
      security: security.value, auth: auth.value, bindUser: bindUser.value.trim(), baseDn: baseDn.value.trim(),
      userOus: ous.value.split('\n').map((o) => o.trim()).filter(Boolean), groupBaseDn: groupBase.value.trim(),
      requiredGroup: requiredGroup.value.trim(), extraFilter: extraFilter.value.trim(), ignoreDisabledAccounts: ignoreDisabled.checked,
      mapping: map, mailAttribute: mailAttr.value.trim(), aliasAttribute: aliasAttr.value.trim(), idAttribute: idAttr.value.trim(),
      syncIntervalHours: Number(interval.value), trustedCertificateSha256: pin.value.trim(), timeoutSeconds: s.timeoutSeconds || 30,
    };
  };
  const savedSettings = JSON.stringify(collect());

  const feedback = h('div', { class: 'stack', id: 'ad-feedback', 'aria-live': 'polite' });
  const preview = h('div', { class: 'stack', id: 'ad-preview', 'aria-live': 'polite' });
  const showProblems = (data, fallback) => fill(feedback, issuesList(((data && data.problems) || [(data && data.message) || fallback]).map((m) => ({ severity: 'Error', message: m }))));

  const testButton = h('button', { type: 'button', id: 'ad-test', text: 'Tester la connexion' });
  testButton.addEventListener('click', async () => {
    testButton.disabled = true;
    fill(feedback, h('p', { class: 'muted', text: 'Connexion à l\'annuaire…' }));
    const t = await api('POST', '/api/directory/ad/test', { settings: collect(), password: password.value || null });
    testButton.disabled = false;
    if (!t.ok) { showProblems(t.data, 'Test impossible.'); return; }
    const d = t.data;
    fill(feedback, d.ok ? h('div', { class: 'ok-box', text: d.message }) : issuesList([{ severity: 'Error', message: d.message }]),
      d.sample && d.sample.length ? h('p', { class: 'muted', text: 'Exemples : ' + d.sample.join(' · ') }) : null,
      d.warnings && d.warnings.length ? issuesList(d.warnings.map((w) => ({ severity: 'Warning', location: w.subject, message: w.message }))) : null);
  });

  // Enregistre les réglages ; renvoie { ok, message } (utilisé aussi par « Publier » et en quittant l'écran).
  async function saveSettings() {
    saveButton.disabled = true;
    const v = await api('PUT', '/api/directory/ad', { settings: collect(), password: password.value || null });
    saveButton.disabled = false;
    if (!v.ok) { showProblems(v.data, 'Enregistrement impossible.'); return { ok: false, message: 'Réglages de l\'Active Directory non enregistrés : ' + ((v.data && v.data.message) || 'réglage invalide') + '.' }; }
    password.value = '';
    toast(v.data.adPasswordSet || auth.value === 'Windows' ? 'Réglages enregistrés.' : 'Réglages enregistrés. Saisissez le mot de passe du compte de lecture.');
    await renderAd(main, { redraw: true });
    return { ok: true };
  }
  // Une seule action principale : « Synchroniser maintenant » quand la synchronisation est activée, sinon l'enregistrement.
  const saveButton = h('button', { type: 'button', class: s.enabled ? '' : 'primary', id: 'ad-save', text: 'Enregistrer les réglages' });
  saveButton.addEventListener('click', () => saveSettings());
  setLeaveGuard(() => (JSON.stringify(collect()) !== savedSettings || password.value ? 'Les réglages de l\'Active Directory ne sont pas enregistrés.' : null), { save: saveSettings });

  const syncButton = h('button', { type: 'button', class: 'primary', id: 'ad-sync', text: 'Synchroniser maintenant' });
  syncButton.addEventListener('click', async () => {
    syncButton.disabled = true;
    fill(preview, h('p', { class: 'muted', text: 'Lecture de l\'Active Directory…' }));
    const p = await api('POST', '/api/directory/ad/preview');
    syncButton.disabled = false;
    if (!p.ok) { fill(preview, issuesList([{ severity: 'Error', message: (p.data && p.data.message) || 'Synchronisation impossible.' }])); return; }
    if (p.data.preview && p.data.preview.token) syncButton.classList.remove('primary');
    fill(preview, h('section', { class: 'card stack dir-result' }, h('h2', { text: 'Aperçu de la synchronisation' }),
      renderChanges(p.data.preview, async () => { await renderAd(main, { redraw: true }); }, () => syncButton.classList.add('primary'))));
  });

  // Résultat d'abord : état de la synchronisation et dernier passage ; un encadré seulement s'il y a un problème.
  const history = ad.history || [];
  const last = history[0];
  const synced = state.directory.filter((x) => x.source === 'ActiveDirectory').length;
  const sentence = (t) => (/[.!?…]$/.test(t) ? t : t + '.');
  const lastLine = last ? sentence('Dernière synchronisation : ' + frDateTime(last.atUtc) + ' — ' + last.outcome + (last.message ? ' : ' + last.message : '')) : null;
  const lastProblem = last && (last.outcome === 'erreur' || last.outcome === 'non appliquée');
  const passwordMissing = s.enabled && s.auth !== 'Windows' && !ad.adPasswordSet;
  const status = h('section', { class: 'card stack dir-ad-status', id: 'ad-status', 'aria-label': 'État de la synchronisation' },
    s.enabled
      ? h('p', { class: 'dir-line ok' }, icon('ok'), h('span', { text: 'Synchronisation activée — ' + INTERVALS[s.syncIntervalHours || 0].toLowerCase() + (synced ? ' · ' + plural(synced, 'personne synchronisée', 'personnes synchronisées') : '') + '.' }))
      : h('p', { class: 'dir-line neutral' }, icon('info'), h('span', { text: s.server ? 'Synchronisation désactivée : cochez « Activer la synchronisation » dans les réglages.' : 'La synchronisation avec l\'Active Directory n\'est pas configurée.' })),
    passwordMissing ? h('div', { class: 'warning-box' }, icon('alert'), h('p', { text: 'Mot de passe du compte de lecture non enregistré : la synchronisation ne peut pas se connecter.' })) : null,
    lastLine ? (lastProblem ? h('div', { class: 'warning-box' }, icon('alert'), h('p', { text: lastLine })) : h('p', { class: 'muted small-text', text: lastLine })) : null);

  // Repliés quand la synchronisation tourne (le résultat d'abord) ; dépliés tant qu'elle n'est pas activée.
  const open = adSettingsOpen !== null ? adSettingsOpen : !s.enabled;
  adSettingsOpen = open;
  const settings = h('details', { class: 'card dir-ad-settings', id: 'ad-settings', open },
    h('summary', { class: 'dir-card-summary' }, h('span', { class: 'dir-card-summary-title', text: 'Réglages de la connexion' }),
      s.server ? h('span', { class: 'muted dir-summary-hint', text: ' — ' + s.server }) : null),
    h('div', { class: 'stack dir-ad-settings-body' },
      h('label', { class: 'check', for: 'ad-enabled' }, enabled, 'Activer la synchronisation avec l\'Active Directory'),
      h('div', { class: 'grid-fields' },
        fieldBox('ad-flavor', 'Type d\'annuaire', flavor),
        fieldBox('ad-server', 'Serveur (contrôleur de domaine)', server, 'Nom seulement, sans « ldap:// ».'),
        fieldBox('ad-port', 'Port', port),
        fieldBox('ad-security', 'Protection de la connexion', security)),
      h('div', { class: 'grid-fields' },
        fieldBox('ad-auth', 'Identification', auth),
        fieldBox('ad-user', 'Compte de lecture', bindUser, 'Un compte sans droit d\'écriture, réservé à cet usage.'),
        fieldBox('ad-password', 'Mot de passe', password)),
      h('div', { class: 'grid-fields' },
        fieldBox('ad-base', 'Racine de l\'annuaire', baseDn),
        fieldBox('ad-ous', 'Unités d\'organisation à reprendre', ous, 'Une par ligne ; vide = toute la racine.'),
        fieldBox('ad-group', 'Seulement les membres du groupe', requiredGroup)),
      h('div', { class: 'grid-fields' },
        fieldBox('ad-interval', 'Synchronisation automatique', interval),
        h('div', { class: 'field dir-check-field' }, h('label', { class: 'check', for: 'ad-ignore-disabled' }, ignoreDisabled, 'Ignorer les comptes désactivés dans l\'Active Directory'))),
      h('details', {}, h('summary', { text: 'Réglages avancés : correspondance des champs, filtre, certificat' }),
        h('div', { class: 'stack dir-advanced' },
          h('p', { class: 'muted', text: 'Attribut LDAP lu pour chaque champ de la signature (vide : champ non repris de l\'annuaire, modifiable dans la console).' }),
          h('div', { class: 'grid-fields' }, mapInputs.map((m) => fieldBox('ad-map-' + m.key, m.label, m.el))),
          h('div', { class: 'grid-fields' },
            fieldBox('ad-mail-attr', 'Attribut de l\'adresse e-mail', mailAttr),
            fieldBox('ad-alias-attr', 'Attribut des alias', aliasAttr, '« proxyAddresses » pour Exchange ; vide : pas d\'alias.'),
            fieldBox('ad-id-attr', 'Identifiant stable', idAttr)),
          h('div', { class: 'grid-fields' },
            fieldBox('ad-group-base', 'Emplacement des groupes', groupBase),
            fieldBox('ad-filter', 'Filtre LDAP supplémentaire', extraFilter),
            fieldBox('ad-pin', 'Empreinte SHA-256 du certificat à accepter', pin, 'Seulement si le certificat du serveur n\'est pas reconnu par Windows.')))),
      h('div', { class: 'row' }, testButton, saveButton),
      feedback));
  settings.addEventListener('toggle', () => { adSettingsOpen = settings.open; });

  const historyBox = h('details', { class: 'card dir-ad-history', id: 'ad-history' },
    h('summary', { class: 'dir-card-summary' }, h('span', { class: 'dir-card-summary-title', text: 'Historique des synchronisations' }),
      h('span', { class: 'muted dir-summary-hint', text: history.length ? ' — ' + plural(history.length, 'passage', 'passages') : ' — aucune pour l\'instant' })),
    history.length ? h('div', { class: 'table-wrap' }, h('table', {},
      h('thead', {}, h('tr', {}, ['Date', 'Résultat', 'Changements', 'Message'].map((t) => h('th', { scope: 'col', text: t })))),
      h('tbody', {}, history.map((e) => h('tr', {},
        h('td', {}, frDateTime(e.atUtc), h('div', { class: 'muted small-text', text: e.trigger })),
        h('td', {}, h('span', { class: 'pill ' + (OUTCOMES[e.outcome] || 'neutral'), text: e.outcome })),
        h('td', { text: changesText(e) }),
        h('td', { text: e.message || '' }))))))
      : h('p', { class: 'muted', text: 'Aucune synchronisation pour l\'instant.' }));

  fill(main,
    pageHeader({
      title: 'Active Directory',
      actions: s.enabled ? [syncButton] : [],
      help: [
        '« Synchroniser maintenant » montre d\'abord les changements (ajouts, modifications, désactivations), consultables nom par nom ; rien n\'est appliqué sans votre validation.',
        'Une personne qui quitte l\'Active Directory est désactivée, jamais supprimée. Les champs repris de l\'Active Directory sont en lecture seule dans la console : ils se corrigent dans l\'Active Directory.',
        'La synchronisation automatique s\'applique d\'office, sauf si beaucoup de personnes seraient désactivées : elle attend alors votre validation. « Seulement les membres du groupe » tient compte des groupes imbriqués.',
        'Le mot de passe du compte de lecture est chiffré sur ce PC ; il n\'est jamais affiché ni renvoyé.',
      ],
    }),
    h('div', { class: 'dir-panel' }, status, preview, settings, historyBox));
}
