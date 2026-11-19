import { state, h, api, toast, issuesList, personName, refreshStatus, navigate, FIELDS, icon } from './core.js';

// ---------- vue : annuaire (chantier annuaire-ad) ----------
// Trois onglets : Personnes (recherche, saisie), Importer un fichier (aperçu avant validation), Active Directory.
// Aucune donnée n'est insérée par innerHTML : tout passe par h() (textContent / attributs).

const KINDS = { User: 'Utilisateur', SharedMailbox: 'Boîte partagée', Service: 'Compte technique' };
const SOURCES = { Manual: 'Console', File: 'Fichier', ActiveDirectory: 'Active Directory' };
const CHANGE_LABELS = { Added: 'Ajout', Updated: 'Modification', Disabled: 'Désactivation', Removed: 'Retrait' };
const EDIT_FIELDS = FIELDS.filter(([key]) => key !== 'email');
const filters = { text: '', kind: '', enabled: '', source: '', group: '' };

function kindLabel(kind) { return KINDS[kind] || KINDS.User; }

function isManaged(person, key) {
  return person && person.source === 'ActiveDirectory' && (person.managedFields || []).some((f) => f.toLowerCase() === key.toLowerCase());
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

// Fenêtre modale (élément <dialog> natif : clavier, Échap et focus gérés par le navigateur).
function modal(title, body, actions) {
  const dialog = h('dialog', { class: 'dir-dialog', 'aria-label': title },
    h('div', { class: 'dir-dialog-head' }, h('h2', { text: title }),
      h('button', { type: 'button', class: 'small', 'aria-label': 'Fermer', text: '✕', onclick: () => dialog.close() })),
    h('div', { class: 'dir-dialog-body' }, body),
    h('div', { class: 'row dir-dialog-actions' }, actions));
  dialog.addEventListener('close', () => dialog.remove());
  document.body.append(dialog);
  dialog.showModal();
  return dialog;
}

function confirmBox(title, message, confirmLabel, danger = true) {
  return new Promise((resolve) => {
    let answer = false;
    const ok = h('button', { type: 'button', class: danger ? 'danger' : 'primary', text: confirmLabel });
    const dialog = modal(title, h('p', { text: message }), [
      h('button', { type: 'button', text: 'Annuler', onclick: () => dialog.close() }), ok]);
    ok.addEventListener('click', () => { answer = true; dialog.close(); });
    dialog.addEventListener('close', () => resolve(answer));
  });
}

// ---------- fiche : ajout / modification ----------

function splitList(text) {
  return text.split(/[\n,;|]/).map((s) => s.trim()).filter((s) => s.length > 0);
}

function openEditor(person) {
  const isNew = !person;
  const p = person || { email: '', kind: 'User', enabled: true, aliases: [], groups: [], fields: {} };
  const ad = p.source === 'ActiveDirectory';
  const error = h('div', { role: 'alert' });
  const lockNote = (key) => (isManaged(p, key) ? h('span', { class: 'dir-lock', title: 'Modifiable seulement dans l\'Active Directory', text: 'AD' }) : null);
  const input = (id, label, value, key, extra = {}) => {
    const el = h('input', { type: 'text', id, value: value || '', disabled: isManaged(p, key), ...extra });
    return { el, wrap: h('div', {}, h('label', { for: id }, label, ' ', lockNote(key)), el) };
  };

  const email = input('dir-email', 'Adresse e-mail', p.email, 'email', { inputmode: 'email', autocomplete: 'off', required: true });
  const kind = h('select', { id: 'dir-kind' }, Object.entries(KINDS).map(([v, t]) => h('option', { value: v, text: t, selected: p.kind === v })));
  const enabled = h('input', { type: 'checkbox', id: 'dir-enabled', checked: p.enabled !== false, disabled: isManaged(p, 'enabled') });
  const aliases = h('textarea', { id: 'dir-aliases', rows: 2, disabled: isManaged(p, 'aliases'), placeholder: 'une adresse par ligne' });
  aliases.value = (p.aliases || []).join('\n');
  const groupList = h('datalist', { id: 'dir-group-list' }, groupsInDirectory().map((g) => h('option', { value: g })));
  const groups = h('textarea', { id: 'dir-groups', rows: 2, disabled: isManaged(p, 'groups'), placeholder: 'un groupe par ligne (ex. Ventes)' });
  groups.value = (p.groups || []).join('\n');

  const fieldInputs = EDIT_FIELDS.map(([key, label]) => ({ key, ...input('dir-f-' + key, label, (p.fields || {})[key], key) }));
  const custom = Object.entries(p.fields || {}).filter(([k]) => k.toLowerCase().startsWith('ext.'));
  const customBox = h('div', { class: 'stack' });
  const addCustom = (name = '', value = '') => {
    const managed = Boolean(name) && isManaged(p, name);
    const row = h('div', { class: 'dir-custom' },
      h('input', { type: 'text', value: name.replace(/^ext\./i, ''), 'aria-label': 'Nom du champ personnalisé', placeholder: 'nom (ex. matricule)', disabled: managed }),
      h('input', { type: 'text', value, 'aria-label': 'Valeur du champ personnalisé', disabled: managed }),
      h('button', { type: 'button', class: 'small danger', text: 'Retirer', disabled: managed, onclick: () => row.remove() }));
    customBox.append(row);
  };
  custom.forEach(([k, v]) => addCustom(k, v));

  const body = h('form', { class: 'stack', novalidate: true },
    ad ? h('p', { class: 'warning-box', text: 'Personne synchronisée depuis l\'Active Directory : les données marquées « AD » se modifient dans l\'Active Directory et seront reprises à la prochaine synchronisation.' }) : null,
    h('div', { class: 'grid-fields' }, email.wrap,
      h('div', {}, h('label', { for: 'dir-kind', text: 'Type' }), kind),
      h('div', {}, h('label', { class: 'check', for: 'dir-enabled' }, enabled, 'Reçoit une signature (actif)', ' ', lockNote('enabled')))),
    h('div', { class: 'grid-2' },
      h('div', {}, h('label', { for: 'dir-groups' }, 'Groupes', ' ', lockNote('groups')), groups, groupList),
      h('div', {}, h('label', { for: 'dir-aliases' }, 'Autres adresses (alias)', ' ', lockNote('aliases')), aliases)),
    h('h3', { text: 'Informations de la signature' }),
    h('div', { class: 'grid-fields' }, fieldInputs.map((f) => f.wrap)),
    h('details', { open: custom.length > 0 }, h('summary', { text: 'Champs personnalisés' }),
      h('p', { class: 'muted small-text', text: 'Utilisables dans les modèles avec {{ext.nom}}.' }), customBox,
      h('button', { type: 'button', class: 'small', text: 'Ajouter un champ', onclick: () => addCustom() })),
    error);

  const save = h('button', { type: 'button', class: 'primary', text: isNew ? 'Ajouter' : 'Enregistrer' });
  const dialog = modal(isNew ? 'Ajouter une personne' : 'Modifier ' + personName(p), body,
    [h('button', { type: 'button', text: 'Annuler', onclick: () => dialog.close() }), save]);
  groups.setAttribute('list', 'dir-group-list');

  save.addEventListener('click', async () => {
    const fields = {};
    for (const f of fieldInputs) fields[f.key] = f.el.value;
    for (const row of customBox.querySelectorAll('.dir-custom')) {
      const [name, value] = row.querySelectorAll('input');
      if (name.value.trim()) fields['ext.' + name.value.trim()] = value.value;
    }
    const payload = {
      email: email.el.value, kind: kind.value, enabled: enabled.checked,
      aliases: splitList(aliases.value), groups: splitList(groups.value), fields,
    };
    save.disabled = true;
    const r = isNew ? await api('POST', '/api/directory/people', payload)
      : await api('PUT', '/api/directory/people/' + encodeURIComponent(p.id), payload);
    save.disabled = false;
    if (!r.ok) {
      error.replaceChildren(issuesList([{ severity: 'Error', message: (r.data && r.data.message) || 'Enregistrement impossible.' }]));
      return;
    }
    dialog.close();
    toast(isNew ? 'Personne ajoutée.' : 'Modifications enregistrées.');
    await refreshStatus();
    await navigate();
  });
  email.el.focus();
}

async function toggleEnabled(p) {
  const payload = { email: p.email, kind: p.kind, enabled: !p.enabled, aliases: p.aliases, groups: p.groups, fields: p.fields };
  const r = await api('PUT', '/api/directory/people/' + encodeURIComponent(p.id), payload);
  if (!r.ok) { toast((r.data && r.data.message) || 'Modification impossible.', true); return; }
  toast(p.enabled ? personName(p) + ' ne recevra plus de signature.' : personName(p) + ' recevra de nouveau sa signature.');
  await navigate();
}

async function removePerson(p) {
  if (!(await confirmBox('Supprimer ' + personName(p) + ' ?', 'La personne sera retirée de l\'annuaire. Elle ne recevra plus de signature après la prochaine publication.', 'Supprimer'))) return;
  const r = await api('DELETE', '/api/directory/people/' + encodeURIComponent(p.id));
  if (!r.ok) { toast((r.data && r.data.message) || 'Suppression impossible.', true); return; }
  toast(personName(p) + ' supprimée de l\'annuaire.');
  await refreshStatus();
  await navigate();
}

function groupsInDirectory() {
  return [...new Set(state.directory.flatMap((p) => p.groups || []))].sort((a, b) => a.localeCompare(b, 'fr'));
}

// ---------- onglet Personnes ----------

function matches(p) {
  const text = filters.text.trim().toLowerCase();
  if (text) {
    const hay = [p.email, ...(p.aliases || []), ...(p.groups || []), ...Object.values(p.fields || {})].join(' ').toLowerCase();
    if (!text.split(/\s+/).every((t) => hay.includes(t))) return false;
  }
  if (filters.kind && p.kind !== filters.kind) return false;
  if (filters.enabled === 'on' && p.enabled === false) return false;
  if (filters.enabled === 'off' && p.enabled !== false) return false;
  if (filters.source && (p.source || 'Manual') !== filters.source) return false;
  if (filters.group && !(p.groups || []).includes(filters.group)) return false;
  return true;
}

function renderPeople(container) {
  const tbody = h('tbody');
  const count = h('p', { class: 'muted small-text', 'aria-live': 'polite' });
  const draw = () => {
    const list = state.directory.filter(matches);
    count.textContent = list.length + ' personne(s) sur ' + state.directory.length;
    tbody.replaceChildren(...list.map((p) => h('tr', { class: p.enabled === false ? 'dir-disabled' : '' },
      h('td', {}, h('button', { type: 'button', class: 'dir-name', text: personName(p), onclick: () => openEditor(p) })),
      // Coupure possible juste avant « @ » (adresses longues sur petit écran).
      h('td', { class: 'dir-address' }, ...(p.email.includes('@') ? [p.email.slice(0, p.email.indexOf('@')), h('wbr'), p.email.slice(p.email.indexOf('@'))] : [p.email])),
      h('td', { text: (p.fields && p.fields.jobTitle) || '—' }),
      h('td', { text: (p.fields && p.fields.department) || '—' }),
      h('td', { text: (p.groups || []).join(', ') || '—' }),
      h('td', { text: kindLabel(p.kind) }),
      h('td', {}, h('span', { class: 'pill ' + (p.enabled === false ? 'neutral' : 'ok'), text: p.enabled === false ? 'Désactivée' : 'Active' }),
        p.source === 'ActiveDirectory' ? h('span', { class: 'pill dir-ad', title: 'Synchronisée depuis l\'Active Directory', text: 'AD' }) : null),
      h('td', { class: 'dir-actions' },
        h('button', { type: 'button', class: 'small', text: 'Modifier', onclick: () => openEditor(p) }),
        isManaged(p, 'enabled') ? null : h('button', { type: 'button', class: 'small', text: p.enabled === false ? 'Activer' : 'Désactiver', onclick: () => toggleEnabled(p) }),
        p.source === 'ActiveDirectory' ? null : h('button', { type: 'button', class: 'small danger icon-only', title: 'Supprimer ' + personName(p), 'aria-label': 'Supprimer ' + personName(p), onclick: () => removePerson(p) },
          icon('close'), h('span', { class: 'sr-only', text: 'Supprimer' }))))));
    if (list.length === 0) tbody.append(h('tr', {}, h('td', { colspan: 8, class: 'empty', text: state.directory.length ? 'Aucune personne ne correspond à la recherche.' : 'Annuaire vide : ajoutez une personne ou importez un fichier.' })));
  };
  const select = (key, label, options) => {
    const el = h('select', { 'aria-label': label }, h('option', { value: '', text: label }), options.map(([v, t]) => h('option', { value: v, text: t, selected: filters[key] === v })));
    el.addEventListener('change', () => { filters[key] = el.value; draw(); });
    return el;
  };
  const search = h('input', { type: 'search', class: 'dir-search', placeholder: 'Rechercher (nom, adresse, fonction, groupe…)', 'aria-label': 'Rechercher dans l\'annuaire', value: filters.text });
  search.addEventListener('input', () => { filters.text = search.value; draw(); });

  container.replaceChildren(
    h('div', { class: 'dir-toolbar' }, search,
      select('kind', 'Tous les types', Object.entries(KINDS)),
      select('enabled', 'Actives et désactivées', [['on', 'Actives'], ['off', 'Désactivées']]),
      select('source', 'Toutes origines', Object.entries(SOURCES)),
      select('group', 'Tous les groupes', groupsInDirectory().map((g) => [g, g]))),
    count,
    h('div', { class: 'table-wrap' }, h('table', {},
      h('thead', {}, h('tr', {}, ['Nom', 'Adresse', 'Fonction', 'Service', 'Groupes', 'Type', 'État', 'Actions'].map((t) => h('th', { scope: 'col', text: t })))),
      tbody)));
  draw();
}

// ---------- aperçu des changements (fichier ou Active Directory) ----------

function describeChange(c) {
  if (c.kind === 'Added') return 'Nouvelle personne';
  if (c.kind === 'Removed') return 'Absente du fichier : retirée de l\'annuaire';
  return c.fields.map((f) => f.label + ' : ' + (f.before || '(vide)') + ' → ' + (f.after || '(vide)')).join(' ; ');
}

function renderChanges(preview, onApplied) {
  const box = h('div', { class: 'stack' });
  const counters = h('div', { class: 'dir-counters' },
    [['added', 'à ajouter'], ['updated', 'à modifier'], ['disabled', 'à désactiver'], ['removed', 'à retirer'], ['unchanged', 'inchangées']]
      .map(([k, t]) => h('div', { class: 'dir-counter ' + k }, h('strong', { text: String(preview[k] || 0) }), h('span', { text: t }))));
  box.append(counters);

  const errors = (preview.errors || []).map((e) => ({ severity: 'Warning', location: 'Ligne ' + e.line, message: e.message }))
    .concat((preview.warnings || []).map((w) => ({ severity: 'Warning', location: w.subject, message: w.message })));
  if (errors.length) box.append(h('details', { open: errors.length <= 5 }, h('summary', { text: errors.length + ' remarque(s) : lignes ou personnes laissées de côté' }), issuesList(errors)));
  if ((preview.ignoredColumns || []).length) box.append(h('p', { class: 'muted', text: 'Colonnes ignorées : ' + preview.ignoredColumns.join(', ') }));

  if (!preview.token) {
    box.append(h('div', { class: 'ok-box', text: 'Aucun changement : l\'annuaire est déjà à jour.' }));
    return box;
  }

  box.append(h('div', { class: 'table-wrap dir-changes' }, h('table', {},
    h('thead', {}, h('tr', {}, ['Changement', 'Personne', 'Détail'].map((t) => h('th', { scope: 'col', text: t })))),
    h('tbody', {}, preview.changes.map((c) => h('tr', {},
      h('td', {}, h('span', { class: 'pill dir-change-' + c.kind.toLowerCase(), text: CHANGE_LABELS[c.kind] || c.kind })),
      h('td', {}, h('strong', { text: c.displayName }), h('div', { class: 'muted small-text', text: c.email })),
      h('td', { text: describeChange(c) })))))));
  if (preview.total > preview.changes.length) box.append(h('p', { class: 'muted', text: 'Seuls les ' + preview.changes.length + ' premiers changements sur ' + preview.total + ' sont affichés.' }));

  const confirm = h('input', { type: 'checkbox', id: 'dir-confirm' });
  if (preview.requiresConfirmation) {
    box.append(h('div', { class: 'warning-box stack' }, h('p', { text: preview.confirmationMessage || 'Changement important.' }),
      h('label', { class: 'check', for: 'dir-confirm' }, confirm, 'J\'ai vérifié : appliquer quand même')));
  }
  const apply = h('button', { type: 'button', class: 'primary', text: 'Valider ces changements' });
  const cancel = h('button', { type: 'button', text: 'Annuler', onclick: () => { box.replaceChildren(h('p', { class: 'muted', text: 'Aperçu annulé : rien n\'a été modifié.' })); } });
  apply.addEventListener('click', async () => {
    if (preview.requiresConfirmation && !confirm.checked) { toast('Cochez la case de confirmation pour appliquer ces changements.', true); return; }
    apply.disabled = true;
    const r = await api('POST', '/api/directory/changes/apply', { token: preview.token, confirm: confirm.checked });
    apply.disabled = false;
    if (!r.ok) { toast((r.data && r.data.message) || 'Application impossible.', true); return; }
    toast('Annuaire mis à jour. Publiez pour envoyer les signatures aux postes.');
    await refreshStatus();
    await onApplied();
  });
  box.append(h('div', { class: 'row' }, apply, cancel), h('p', { class: 'muted small-text', text: 'Rien n\'est modifié tant que vous n\'avez pas validé.' }));
  return box;
}

// ---------- onglet Importer un fichier ----------

function renderImport(container) {
  const result = h('div', { class: 'stack', 'aria-live': 'polite' });
  const fileInput = h('input', { type: 'file', id: 'dir-file', accept: '.csv,text/csv' });
  const mode = (value, title, text, checked) => h('label', { class: 'scenario' },
    h('input', { type: 'radio', name: 'dir-mode', value, checked }), h('span', {}, h('strong', { text: title }), h('span', { class: 'muted', text })));
  const modes = h('div', { class: 'scenarios', role: 'radiogroup', 'aria-label': 'Mode d\'import' },
    mode('merge', 'Ajouter et mettre à jour', 'Les personnes absentes du fichier sont conservées. Seules les colonnes du fichier sont modifiées.', true),
    mode('replace', 'Remplacer l\'annuaire', 'Les personnes absentes du fichier sont retirées (sauf celles de l\'Active Directory).', false));
  const previewButton = h('button', { type: 'button', class: 'primary', text: 'Voir les changements' });
  previewButton.addEventListener('click', async () => {
    const file = fileInput.files && fileInput.files[0];
    if (!file) { toast('Choisissez d\'abord un fichier.', true); return; }
    const chosen = container.querySelector('input[name="dir-mode"]:checked').value;
    previewButton.disabled = true;
    const r = await api('POST', '/api/directory/import/preview?mode=' + chosen, await file.arrayBuffer(), true);
    previewButton.disabled = false;
    const data = r.data || {};
    if (!r.ok) {
      const errors = (data.errors || []).map((e) => ({ severity: 'Error', location: 'Ligne ' + e.line, message: e.message }));
      result.replaceChildren(h('h3', { text: 'Fichier refusé' }), issuesList(errors.length ? errors : [{ severity: 'Error', message: 'Fichier illisible.' }]));
      return;
    }
    result.replaceChildren(h('h3', { text: 'Aperçu des changements — ' + file.name }), renderChanges(data, async () => { location.hash = '#/directory'; await navigate(); }));
  });

  container.replaceChildren(h('div', { class: 'card stack' },
    h('p', { text: 'Fichier Excel enregistré au format CSV (« CSV UTF-8 » ou « CSV séparateur point-virgule »). Une ligne par personne ; la colonne « Adresse e-mail » est obligatoire.' }),
    h('div', { class: 'row' }, h('button', { type: 'button', onclick: downloadCsvTemplate, text: 'Télécharger un fichier exemple' }),
      h('button', { type: 'button', onclick: () => download('/api/directory/export'), text: 'Exporter l\'annuaire actuel' })),
    h('div', {}, h('label', { for: 'dir-file', text: 'Fichier à importer' }), fileInput),
    modes, h('div', { class: 'row' }, previewButton)), h('div', { class: 'card dir-result' }, result));
  result.append(h('p', { class: 'muted', text: 'Choisissez un fichier puis « Voir les changements » : vous pourrez vérifier avant de valider.' }));
}

// ---------- onglet Active Directory ----------

const SECURITY = { Ldaps: 'LDAPS — connexion chiffrée (port 636, recommandé)', StartTls: 'StartTLS — chiffrement négocié (port 389)', None: 'Sans TLS (Windows : Kerberos signé et chiffré)' };
const INTERVALS = { 0: 'Manuelle uniquement', 1: 'Toutes les heures', 2: 'Toutes les 2 heures', 4: 'Toutes les 4 heures', 6: 'Toutes les 6 heures', 12: 'Toutes les 12 heures', 24: 'Une fois par jour' };
const OUTCOMES = { 'appliquée': 'ok', 'aucun changement': 'neutral', 'aperçu': 'neutral', 'non appliquée': 'warning', erreur: 'none' };

function frDateTime(iso) {
  const d = new Date(iso);
  return d.toLocaleDateString('fr-FR') + ' ' + d.toLocaleTimeString('fr-FR', { hour: '2-digit', minute: '2-digit' });
}

async function renderAd(container) {
  const r = await api('GET', '/api/directory/ad');
  const ad = r.data || {};
  const s = ad.settings || {};
  const field = (id, label, el, help) => h('div', {}, h('label', { for: id, text: label }), el, help ? h('p', { class: 'muted small-text', text: help }) : null);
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

  const feedback = h('div', { class: 'stack', 'aria-live': 'polite' });
  const preview = h('div', { class: 'stack', 'aria-live': 'polite' });
  const showProblems = (data, fallback) => feedback.replaceChildren(issuesList(((data && data.problems) || [(data && data.message) || fallback]).map((m) => ({ severity: 'Error', message: m }))));

  const testButton = h('button', { type: 'button', text: 'Tester la connexion' });
  testButton.addEventListener('click', async () => {
    testButton.disabled = true;
    feedback.replaceChildren(h('p', { class: 'muted', text: 'Connexion à l\'annuaire…' }));
    const t = await api('POST', '/api/directory/ad/test', { settings: collect(), password: password.value || null });
    testButton.disabled = false;
    if (!t.ok) { showProblems(t.data, 'Test impossible.'); return; }
    const d = t.data;
    feedback.replaceChildren(d.ok ? h('div', { class: 'ok-box', text: d.message }) : issuesList([{ severity: 'Error', message: d.message }]),
      d.sample && d.sample.length ? h('p', { class: 'muted', text: 'Exemples : ' + d.sample.join(' · ') }) : null,
      d.warnings && d.warnings.length ? issuesList(d.warnings.map((w) => ({ severity: 'Warning', location: w.subject, message: w.message }))) : null);
  });

  const saveButton = h('button', { type: 'button', class: 'primary', text: 'Enregistrer les réglages' });
  saveButton.addEventListener('click', async () => {
    saveButton.disabled = true;
    const v = await api('PUT', '/api/directory/ad', { settings: collect(), password: password.value || null });
    saveButton.disabled = false;
    if (!v.ok) { showProblems(v.data, 'Enregistrement impossible.'); return; }
    password.value = '';
    toast(v.data.adPasswordSet || auth.value === 'Windows' ? 'Réglages enregistrés.' : 'Réglages enregistrés. Saisissez le mot de passe du compte de lecture.');
    await renderAd(container);
  });

  const syncButton = h('button', { type: 'button', text: 'Synchroniser maintenant' });
  syncButton.disabled = !s.enabled;
  syncButton.addEventListener('click', async () => {
    syncButton.disabled = true;
    preview.replaceChildren(h('p', { class: 'muted', text: 'Lecture de l\'Active Directory…' }));
    const p = await api('POST', '/api/directory/ad/preview');
    syncButton.disabled = false;
    if (!p.ok) { preview.replaceChildren(issuesList([{ severity: 'Error', message: (p.data && p.data.message) || 'Synchronisation impossible.' }])); return; }
    preview.replaceChildren(h('h3', { text: 'Aperçu de la synchronisation' }), renderChanges(p.data.preview, async () => { await renderAd(container); }));
  });

  const history = ad.history || [];
  const last = history[0];
  const status = h('div', { class: 'card dir-ad-status' },
    h('div', { class: 'row' }, h('span', { class: 'pill ' + (s.enabled ? 'ok' : 'neutral'), text: s.enabled ? 'Synchronisation activée' : 'Synchronisation désactivée' }),
      s.enabled ? h('span', { class: 'muted', text: INTERVALS[s.syncIntervalHours || 0] }) : null,
      h('span', { class: 'muted', text: s.auth === 'Windows' ? 'Compte Windows du service' : ad.adPasswordSet ? 'Mot de passe enregistré (protégé)' : 'Mot de passe non enregistré' })),
    last ? h('p', { text: 'Dernière synchronisation : ' + frDateTime(last.atUtc) + ' — ' + last.outcome + (last.message ? ' : ' + last.message : '') }) : h('p', { class: 'muted', text: 'Aucune synchronisation pour l\'instant.' }));

  container.replaceChildren(status,
    h('div', { class: 'card stack' },
      h('h2', { text: 'Connexion à l\'annuaire' }),
      h('label', { class: 'check', for: 'ad-enabled' }, enabled, 'Activer la synchronisation avec l\'Active Directory'),
      h('div', { class: 'grid-fields' },
        field('ad-flavor', 'Type d\'annuaire', flavor),
        field('ad-server', 'Serveur (contrôleur de domaine)', server, 'Nom seulement, sans « ldap:// ».'),
        field('ad-port', 'Port', port),
        field('ad-security', 'Protection de la connexion', security)),
      h('div', { class: 'grid-fields' },
        field('ad-auth', 'Identification', auth),
        field('ad-user', 'Compte de lecture', bindUser, 'Un compte sans droit d\'écriture, réservé à cet usage.'),
        field('ad-password', 'Mot de passe', password, 'Chiffré sur ce PC ; jamais affiché ni renvoyé.')),
      h('div', { class: 'grid-fields' },
        field('ad-base', 'Racine de l\'annuaire', baseDn, 'Par exemple « DC=exemple,DC=fr ».'),
        field('ad-ous', 'Unités d\'organisation à reprendre', ous, 'Une par ligne ; vide = toute la racine.'),
        field('ad-group', 'Seulement les membres du groupe', requiredGroup, 'Groupes imbriqués compris.')),
      h('div', { class: 'grid-fields' },
        field('ad-interval', 'Synchronisation automatique', interval, 'Appliquée d\'office, sauf si beaucoup de personnes seraient désactivées.'),
        h('div', {}, h('label', { class: 'check', for: 'ad-ignore-disabled' }, ignoreDisabled, 'Ignorer les comptes désactivés dans l\'Active Directory'))),
      h('details', {}, h('summary', { text: 'Réglages avancés : correspondance des champs, filtre, certificat' }),
        h('div', { class: 'stack dir-advanced' },
          h('p', { class: 'muted', text: 'Attribut LDAP lu pour chaque champ de la signature (vide : champ non repris de l\'annuaire, modifiable dans la console).' }),
          h('div', { class: 'grid-fields' }, mapInputs.map((m) => field('ad-map-' + m.key, m.label, m.el))),
          h('div', { class: 'grid-fields' },
            field('ad-mail-attr', 'Attribut de l\'adresse e-mail', mailAttr),
            field('ad-alias-attr', 'Attribut des alias', aliasAttr, '« proxyAddresses » pour Exchange ; vide : pas d\'alias.'),
            field('ad-id-attr', 'Identifiant stable', idAttr)),
          h('div', { class: 'grid-fields' },
            field('ad-group-base', 'Emplacement des groupes', groupBase),
            field('ad-filter', 'Filtre LDAP supplémentaire', extraFilter),
            field('ad-pin', 'Empreinte SHA-256 du certificat à accepter', pin, 'Seulement si le certificat du serveur n\'est pas reconnu par Windows.')))),
      h('div', { class: 'row' }, testButton, saveButton, syncButton),
      feedback),
    h('div', { class: 'card stack' }, h('h2', { text: 'Synchronisation' }),
      h('p', { class: 'muted', text: '« Synchroniser maintenant » montre d\'abord les changements (ajouts, modifications, désactivations) ; rien n\'est appliqué sans votre validation. Une personne qui quitte l\'Active Directory est désactivée, jamais supprimée.' }),
      preview),
    h('div', { class: 'card stack' }, h('h2', { text: 'Historique' }),
      history.length ? h('div', { class: 'table-wrap' }, h('table', {},
        h('thead', {}, h('tr', {}, ['Date', 'Déclenchement', 'Résultat', 'Ajouts', 'Modifications', 'Désactivations', 'Message'].map((t) => h('th', { scope: 'col', text: t })))),
        h('tbody', {}, history.map((e) => h('tr', {},
          h('td', { text: frDateTime(e.atUtc) }), h('td', { text: e.trigger }),
          h('td', {}, h('span', { class: 'pill ' + (OUTCOMES[e.outcome] || 'neutral'), text: e.outcome })),
          h('td', { text: String(e.added) }), h('td', { text: String(e.updated) }), h('td', { text: String(e.disabled) }),
          h('td', { text: e.message || '' }))))))
        : h('p', { class: 'empty', text: 'Aucune synchronisation pour l\'instant.' })));
}

// ---------- écran ----------

const TABS = [['people', 'Personnes'], ['import', 'Importer un fichier'], ['ad', 'Active Directory']];

export async function renderDirectory(main, arg) {
  const tab = TABS.some(([k]) => k === arg) ? arg : 'people';
  const panel = h('div', { class: 'dir-panel', role: 'tabpanel', id: 'dir-panel', 'aria-labelledby': 'dir-tab-' + tab });
  const tabs = h('div', { class: 'tabs', role: 'tablist', 'aria-label': 'Annuaire' }, TABS.map(([k, t]) => h('button', {
    type: 'button', class: 'tab', role: 'tab', id: 'dir-tab-' + k, 'aria-selected': String(k === tab), 'aria-controls': 'dir-panel',
    text: t, onclick: () => { location.hash = '#/directory' + (k === 'people' ? '' : '/' + k); },
  })));
  const ads = state.directory.filter((p) => p.source === 'ActiveDirectory').length;
  main.replaceChildren(
    h('div', { class: 'page-head' },
      h('div', {}, h('h1', { text: 'Annuaire' }), h('p', { class: 'muted', text: 'Les informations des signatures (nom, fonction, téléphones, groupes) viennent de l\'annuaire : saisie ici, fichier Excel ou Active Directory.'
        + (ads ? ' ' + ads + ' personne(s) synchronisée(s) depuis l\'Active Directory.' : '') })),
      h('div', { class: 'row' },
        h('button', { type: 'button', class: 'primary', text: 'Ajouter une personne', onclick: () => openEditor(null) }),
        h('button', { type: 'button', text: 'Exporter (Excel)', onclick: () => download('/api/directory/export') }))),
    tabs, panel);
  if (tab === 'people') renderPeople(panel);
  else if (tab === 'import') renderImport(panel);
  else await renderAd(panel);
}
