// Chantier B (modèles) : éditeur d'un modèle en deux volets. À gauche, la structure de la signature (logo, identité,
// coordonnées, bannière…) : un clic sur un bloc ouvre ses réglages, un seul à la fois. À droite, l'aperçu reste visible,
// pour une personne de l'annuaire ou un profil d'essai, avec les lignes masquées expliquées. Annuler / Rétablir
// (Ctrl+Z / Ctrl+Y), enregistrement (Ctrl+S), onglets « Modifier / Aperçu » sur tablette.
// Un nouveau modèle (#/templates/nouveau?depart=…&nom=…) n'est créé qu'au premier « Enregistrer ».
import {
  FIELDS, FONTS, LINK_KINDS, state, h, api, notify, debounce, fitImage, imagePicker, previewFrame, personName,
  refreshStatus, setLeaveGuard, goWithReturn, contextLink, routeHref, badge, icon, emptyState,
} from './core.js';
import { stateBadge, impactSentence, ruleSentence, frenchDay } from './ui-modeles-commun.js';

// Types de blocs proposés (libellé, symbole, aide courte).
const BLOCKS = {
  image: { label: 'Logo ou image', icon: '▣', help: 'Logo choisi sur le PC' },
  text: { label: 'Texte', icon: 'T', help: 'Nom, fonction, phrase libre…' },
  field: { label: 'Coordonnée', icon: '☎', help: '« Tél. : 01 23… », masquée si vide' },
  banner: { label: 'Bannière', icon: '▭', help: 'Image cliquable de campagne' },
  social: { label: 'Réseaux sociaux', icon: '#', help: 'LinkedIn, Facebook…' },
  links: { label: 'Liens', icon: '🔗', help: 'Site web, prise de rendez-vous…' },
  disclaimer: { label: 'Mentions légales', icon: '§', help: 'Petit texte en bas' },
  columns: { label: 'Colonnes', icon: '▥', help: 'Logo à gauche, texte à droite…' },
  separator: { label: 'Séparateur', icon: '—', help: 'Trait horizontal' },
  spacer: { label: 'Espace', icon: '↕', help: 'Espace vertical' },
};
const OPERATORS = { NotEmpty: 'est rempli', Empty: 'est vide', EqualsValue: 'vaut', NotEqualsValue: 'ne vaut pas' };
const ALIGNS = { Top: 'En haut', Middle: 'Au milieu', Bottom: 'En bas' };
const NETWORKS = [
  ['LinkedIn', 'https://www.linkedin.com/company/…'], ['Facebook', 'https://www.facebook.com/…'], ['Instagram', 'https://www.instagram.com/…'],
  ['X (Twitter)', 'https://x.com/…'], ['YouTube', 'https://www.youtube.com/@…'], ['TikTok', 'https://www.tiktok.com/@…'], ['Autre', 'https://…'],
];
const TEST_PROFILES = [['nom-long', 'Nom long'], ['sans-telephone', 'Téléphone absent'], ['boite-partagee', 'Boîte partagée']];
const MAX_PERSON_OPTIONS = 300;
const PHONE_WIDTH = 360;
const HISTORY_LIMIT = 200;

const clone = (value) => JSON.parse(JSON.stringify(value));
const fold = (text) => String(text || '').normalize('NFD').replace(/[̀-ͯ]/g, '').toLowerCase();
const plural = (n, one, many) => n + ' ' + (n > 1 ? many : one);

// Nom compréhensible d'un bloc dans la structure : « Logo », « Identité », « Coordonnée : Mobile »…
function blockRole(block) {
  const text = String(block.text || '');
  switch (block.type) {
    case 'image': return /logo/i.test(block.altText || '') ? 'Logo' : 'Image';
    case 'text':
      if (/\{\{\s*(displayName|givenName|surname)\b/.test(text)) return 'Identité';
      if (/\{\{\s*(jobTitle|department|company)\b/.test(text)) return 'Fonction et service';
      return 'Texte';
    case 'field': {
      const label = String(block.label || '').replace(/\s*:\s*$/, '').trim();
      return 'Coordonnée' + (label ? ' : ' + label : '');
    }
    default: return BLOCKS[block.type] ? BLOCKS[block.type].label : block.type;
  }
}

function blockIcon(block) {
  return BLOCKS[block.type] ? BLOCKS[block.type].icon : '?';
}

// Résumé affiché à côté du nom du bloc.
function summary(block) {
  const cut = (s) => { const t = String(s || '').replace(/\s+/g, ' ').trim(); return t.length > 46 ? t.slice(0, 45) + '…' : t; };
  switch (block.type) {
    case 'text': case 'disclaimer': return cut(block.text);
    case 'field': return cut(block.value);
    case 'image': case 'banner': return cut(block.altText) || (/^asset:/.test(block.source || '') ? 'image du PC' : '');
    case 'links': case 'social': return cut((block.items || []).map((i) => i.label).filter(Boolean).join(', '));
    case 'columns': return plural((block.columns || []).length, 'colonne', 'colonnes');
    case 'spacer': return (block.heightPx || 0) + ' px';
    default: return '';
  }
}

function newBlock(type) {
  switch (type) {
    case 'text': return { type, text: 'Votre texte', bold: false, italic: false };
    case 'field': return { type, label: 'Tél. :', value: '{{telephone}}', link: 'Phone' };
    case 'image': return { type, source: 'https://', altText: 'Logo', widthPx: 120, heightPx: 40 };
    case 'banner': return { type, source: 'https://', altText: '', widthPx: 500, heightPx: 100, linkUrl: 'https://' };
    case 'social': return { type, iconSizePx: 20, items: [{ label: 'LinkedIn', url: '', iconSource: null }] };
    case 'separator': return { type, thicknessPx: 1 };
    case 'spacer': return { type, heightPx: 8 };
    case 'links': return { type, items: [{ label: 'Notre site', url: 'https://' }] };
    case 'disclaimer': return { type, text: 'Ce message est confidentiel.', fontSizePx: 10, color: '#777777' };
    case 'columns': return {
      type,
      columns: [
        { widthPx: null, verticalAlign: 'Top', paddingRightPx: 12, blocks: [{ type: 'text', text: '{{displayName}}', bold: true }] },
        { widthPx: null, verticalAlign: 'Top', paddingRightPx: 12, blocks: [{ type: 'field', label: 'Tél. :', value: '{{telephone}}', link: 'Phone' }] },
      ],
    };
    default: return null;
  }
}

// « Bloc 3 › colonne 2 › Bloc 1 » → « 3/2/1 » (emplacement des erreurs et des lignes masquées).
function locationKey(location) {
  const m = /^Bloc (\d+)(?: › colonne (\d+) › Bloc (\d+))?/.exec(location || '');
  if (!m) return null;
  return m[2] ? m[1] + '/' + m[2] + '/' + m[3] : m[1];
}

// ---------- raccourcis clavier de l'éditeur ouvert ----------
let activeEditor = null;
document.addEventListener('keydown', (e) => {
  if (!activeEditor || !activeEditor.isActive() || document.querySelector('dialog[open]')) return;
  if (!(e.ctrlKey || e.metaKey) || e.altKey) return;
  const key = e.key.toLowerCase();
  if (key === 's') { e.preventDefault(); activeEditor.save(); } else if (key === 'z' && !e.shiftKey) { e.preventDefault(); activeEditor.undo(); } else if (key === 'y' || (key === 'z' && e.shiftKey)) { e.preventDefault(); activeEditor.redo(); }
});

// Après le premier enregistrement d'un nouveau modèle, l'éditeur se rouvre sur le modèle créé avec l'étape suivante.
let afterSave = null;

export async function renderTemplateEditor(main, id, params) {
  let isNew = id === 'nouveau';
  let template;
  let usage = null;
  if (isNew) {
    const r = await api('GET', '/api/templates/starters');
    if (!r.ok || !Array.isArray(r.data) || !r.data.length) {
      main.replaceChildren(h('div', { class: 'unavailable-box', role: 'alert' }, icon('alert'),
        h('p', { text: 'Points de départ indisponibles : la console ne répond pas.' }),
        h('button', { type: 'button', onclick: () => renderTemplateEditor(main, id, params), text: 'Réessayer' })));
      return;
    }
    const wanted = params.get('depart') || 'vierge';
    const starter = r.data.find((s) => s.id === wanted) || r.data.find((s) => s.id === 'vierge') || r.data[0];
    template = clone(starter.template);
    template.id = '';
    template.name = (params.get('nom') || starter.name).trim().slice(0, 80) || starter.name;
  } else {
    const [res, use] = await Promise.all([api('GET', '/api/templates/' + encodeURIComponent(id)), api('GET', '/api/templates/' + encodeURIComponent(id) + '/usage')]);
    if (!res.ok) {
      main.replaceChildren(emptyState({ icon: 'template', title: 'Modèle introuvable', text: 'Il a peut-être été supprimé.', action: h('a', { class: 'btn-link', href: '#/templates', text: 'Voir tous les modèles' }) }));
      return;
    }
    template = res.data;
    usage = use.ok ? use.data : null;
  }
  template.style = template.style || {};
  template.blocks = template.blocks || [];

  // ---------- état de l'éditeur ----------
  const snap = () => JSON.stringify({ name: template.name, style: template.style, blocks: template.blocks, customHtml: template.customHtml || null, customText: template.customText || null, placement: template.placement || 'Replace', removeImages: template.removeImages || [] });
  let savedSnap = isNew ? null : snap();
  let current = snap();
  const past = [];
  const future = [];
  let lastRecord = { kind: null, key: null, at: 0 };
  let selectedRef = null;
  let pane = 'edit';
  let previewMode = 'desktop';
  let lastPreview = null;
  let issuesByBlock = new Map();
  let hiddenByBlock = new Map();
  let drag = null;
  let expert = Boolean(template.customHtml && template.customHtml.trim());
  const justSaved = afterSave && afterSave.id === template.id ? afterSave : null;
  afterSave = null;

  const people = state.directory
    .filter((p) => p.enabled !== false && (p.kind === 'User' || p.kind === 'SharedMailbox'))
    .sort((a, b) => personName(a).localeCompare(personName(b), 'fr'));
  let previewFor = usage && usage.samplePersonId && people.some((p) => p.id === usage.samplePersonId)
    ? 'p:' + usage.samplePersonId
    : people.length ? 'p:' + (people.find((p) => p.kind === 'User') || people[0]).id : 'essai:nom-long';

  const isDirty = () => savedSnap === null || snap() !== savedSnap;

  // ---------- éléments ----------
  const root = h('div', { class: 'tpl-editor', 'data-pane': 'edit' });
  const live = h('div', { class: 'tpl-sr-only', 'aria-live': 'polite' });
  const announce = (message) => { live.textContent = ''; setTimeout(() => { live.textContent = message; }, 30); };
  const titleText = h('span', { text: template.name });
  const stateHolder = h('span', { class: 'tpl-state' });
  const dirtyBadge = badge('Modifications non enregistrées', 'warning');
  dirtyBadge.id = 'tpl-dirty';
  const undoButton = h('button', { type: 'button', class: 'small', id: 'tpl-undo', title: 'Annuler la dernière modification (Ctrl+Z)', 'aria-keyshortcuts': 'Control+Z', onclick: () => undo() }, h('span', { 'aria-hidden': 'true', text: '↶ ' }), h('span', { text: 'Annuler' }));
  const redoButton = h('button', { type: 'button', class: 'small', id: 'tpl-redo', title: 'Rétablir (Ctrl+Y)', 'aria-keyshortcuts': 'Control+Y', onclick: () => redo() }, h('span', { text: 'Rétablir' }), h('span', { 'aria-hidden': 'true', text: ' ↷' }));
  const saveButton = h('button', { type: 'button', class: 'primary', id: 'tpl-save', title: 'Enregistrer (Ctrl+S)', 'aria-keyshortcuts': 'Control+S', onclick: () => save(), text: 'Enregistrer' });
  const saveError = h('div', { class: 'error-box', role: 'alert', hidden: true, id: 'tpl-save-error' });
  const impactBox = h('div', { class: 'tpl-impact', id: 'tpl-impact' });
  const nextBox = h('div', { class: 'tpl-next', id: 'tpl-next', role: 'status', hidden: true });
  const generalBox = h('div', { class: 'stack' });
  const blocksBox = h('div', { class: 'block-list', 'data-depth': '0', role: 'list', 'aria-label': 'Structure de la signature' });
  const removedNotice = h('div', { 'aria-live': 'polite' });
  const previewBox = h('div', { class: 'tpl-preview', id: 'tpl-preview-box' });
  const hiddenSummary = h('div', { class: 'tpl-hidden-summary', id: 'tpl-hidden-summary' });
  const issuesBox = h('div', { id: 'tpl-issues' });

  // ---------- historique : annuler / rétablir ----------
  function commit(kind = 'edit', key = null) {
    const s = snap();
    if (s === current) return;
    const now = Date.now();
    const coalesce = kind === 'type' && lastRecord.kind === 'type' && lastRecord.key === key && now - lastRecord.at < 1200;
    if (!coalesce) {
      past.push(current);
      if (past.length > HISTORY_LIMIT) past.shift();
    }
    future.length = 0;
    current = s;
    lastRecord = { kind, key, at: now };
    afterChange();
  }

  function afterChange() {
    updateDirty();
    updateHistoryButtons();
    nextBox.hidden = true;
    impactBox.hidden = false;
    refreshPreview();
  }

  function undo() {
    if (!past.length) return;
    future.push(current);
    current = past.pop();
    restore(current);
    announce('Modification annulée.');
  }

  function redo() {
    if (!future.length) return;
    past.push(current);
    current = future.pop();
    restore(current);
    announce('Modification rétablie.');
  }

  function restore(s) {
    const previousKey = selectedRef ? keyOf(selectedRef) : null;
    const focusKey = document.activeElement && document.activeElement.dataset ? document.activeElement.dataset.focus : null;
    const data = JSON.parse(s);
    template.name = data.name;
    for (const k of Object.keys(template.style)) delete template.style[k];
    Object.assign(template.style, data.style || {});
    template.blocks.splice(0, template.blocks.length, ...(data.blocks || []));
    template.customHtml = data.customHtml;
    template.customText = data.customText;
    template.placement = data.placement || 'Replace';
    template.removeImages = Array.isArray(data.removeImages) ? data.removeImages : [];
    expert = Boolean(template.customHtml && template.customHtml.trim());
    selectedRef = previousKey ? blockAt(previousKey) || null : null;
    lastRecord = { kind: null, key: null, at: 0 };
    redrawAll();
    if (focusKey) {
      const target = root.querySelector('[data-focus="' + CSS.escape(focusKey) + '"]');
      if (target) target.focus({ preventScroll: true });
    }
    afterChange();
  }

  function updateHistoryButtons() {
    undoButton.disabled = past.length === 0;
    redoButton.disabled = future.length === 0;
  }

  function updateDirty() {
    const dirty = isDirty();
    dirtyBadge.hidden = !dirty || isNew;
    if (dirty) document.body.dataset.unsaved = '1'; else delete document.body.dataset.unsaved;
    stateHolder.replaceChildren(isNew ? stateBadge('draft') : (stateBadge(usage && usage.state, usage && usage.publishedVersion) || ''));
  }

  // ---------- recherche des blocs ----------
  function forEachBlock(fn) {
    template.blocks.forEach((b, i) => {
      fn(b, String(i + 1));
      if (b.type === 'columns') (b.columns || []).forEach((c, ci) => (c.blocks || []).forEach((inner, j) => fn(inner, (i + 1) + '/' + (ci + 1) + '/' + (j + 1))));
    });
  }

  function keyOf(block) {
    let found = null;
    forEachBlock((b, key) => { if (b === block) found = key; });
    return found;
  }

  function blockAt(key) {
    const parts = String(key).split('/').map(Number);
    let block = template.blocks[parts[0] - 1];
    if (block && parts.length === 3) block = (((block.columns || [])[parts[1] - 1] || {}).blocks || [])[parts[2] - 1];
    return block;
  }

  function friendlyLocation(location) {
    const key = locationKey(location);
    if (!key) return location;
    const block = blockAt(key);
    const parts = key.split('/');
    let text = 'Bloc ' + parts[0];
    if (parts.length === 3) text += ', colonne ' + parts[1] + ', bloc ' + parts[2];
    return text + (block ? ' (' + blockRole(block) + ')' : '');
  }

  // ---------- aperçu ----------
  const previewPayload = () => (previewFor.startsWith('essai:')
    ? { template, testProfile: previewFor.slice(6) }
    : { template, personId: previewFor.slice(2) });

  // Une réponse arrivée en retard (requête partie avant la dernière modification) n'écrase jamais l'aperçu le plus récent.
  let previewSeq = 0;
  const refreshPreview = debounce(async () => {
    const seq = ++previewSeq;
    const r = await api('POST', '/api/preview', previewPayload());
    if (!r.data || seq !== previewSeq) return;
    lastPreview = r.data;
    const issues = [...(r.data.issues || []), ...(r.data.warnings || [])];
    issuesByBlock = groupBy(issues, (i) => locationKey(i.location));
    hiddenByBlock = groupBy(r.data.hidden || [], (x) => locationKey(x.location));
    drawPreview();
    drawIssues(issues);
    drawHidden();
    markBlocks();
  }, 300);

  function groupBy(list, keyFn) {
    const map = new Map();
    for (const item of list) {
      const key = keyFn(item);
      if (!key) continue;
      if (!map.has(key)) map.set(key, []);
      map.get(key).push(item);
    }
    return map;
  }

  function previewLabel() {
    if (lastPreview && lastPreview.personLabel) return lastPreview.personLabel.startsWith('profil') ? 'le ' + lastPreview.personLabel : lastPreview.personLabel;
    const p = people.find((x) => 'p:' + x.id === previewFor);
    return p ? personName(p) : 'la personne choisie';
  }

  // « Ligne masquée car le mobile est vide pour Jean Martin. »
  const reasonFor = (list) => list.map((x) => x.reason.replace(/\.$/, '') + ' pour ' + previewLabel() + '.').join(' ');

  function drawPreview() {
    if (!lastPreview) return;
    if (!lastPreview.ok) {
      previewBox.replaceChildren(h('div', { class: 'warning-box' }, icon('alert'), h('p', { text: 'Aperçu indisponible tant que les erreurs (voir « Vérifications ») ne sont pas corrigées.' })));
      return;
    }
    if (previewMode === 'text') {
      previewBox.replaceChildren(h('pre', { class: 'preview-text', text: (template.placement === 'AppendToPersonal' ? '[Signature écrite par ' + previewLabel() + ' dans Outlook — non modifiée]\n\n' : '') + lastPreview.text }),
        h('p', { class: 'muted small-text', text: 'Version envoyée aux messageries qui n\'affichent pas la mise en forme.' }));
      return;
    }
    // Complément : la place de la signature personnelle (écrite dans Outlook, jamais modifiée) est montrée au-dessus.
    const frame = previewFrame(template.placement === 'AppendToPersonal' ? personalPlaceholder() + lastPreview.html : lastPreview.html);
    previewBox.replaceChildren(previewMode === 'phone'
      ? h('div', { class: 'tpl-phone' }, frame)
      : frame);
    if (previewMode === 'phone') previewBox.append(h('p', { class: 'muted small-text', text: 'Largeur d\'un téléphone (' + PHONE_WIDTH + ' px) : un élément plus large oblige le lecteur à faire défiler.' }));
  }

  // Bloc d'illustration (aperçu seulement) : texte fixe, nom échappé ; jamais publié.
  function personalPlaceholder() {
    const escape = (t) => String(t).replace(/[&<>"']/g, (c) => ({ '&': '&amp;', '<': '&lt;', '>': '&gt;', '"': '&quot;', '\'': '&#39;' }[c]));
    return '<div style="border:1px dashed #9aa4b2;border-radius:6px;padding:8px 10px;margin:0 0 6px;color:#6b7686;font-family:Arial,sans-serif;font-size:12px;background:#f7f8fa">'
      + '<strong>Signature écrite par ' + escape(previewLabel()) + ' dans Outlook</strong><br>Nom, fonction, coordonnées… : reprise telle quelle, jamais modifiée.'
      + ((template.removeImages || []).length ? '<br>Les images à retirer y sont enlevées si le poste les reconnaît.' : '') + '</div>';
  }

  function drawHidden() {
    const hidden = (lastPreview && lastPreview.hidden) || [];
    if (!hidden.length || expert) { hiddenSummary.replaceChildren(); return; }
    hiddenSummary.replaceChildren(
      h('p', { class: 'small-text' }, h('strong', { text: 'Pour ' + previewLabel() + ' : ' }), plural(hidden.length, 'ligne masquée', 'lignes masquées') + ' (rien d\'inutile dans la signature).'),
      h('ul', { class: 'tpl-hidden-list' }, hidden.map((x) => {
        const key = locationKey(x.location);
        return h('li', {}, key
          ? h('button', { type: 'button', class: 'tpl-link-button', onclick: () => revealBlock(key), text: friendlyLocation(x.location) + ' — ' + x.reason })
          : h('span', { text: x.reason }));
      })));
  }

  function drawIssues(issues) {
    if (!issues.length) {
      issuesBox.replaceChildren(h('div', { class: 'ok-box', text: 'Aucun problème détecté : le modèle peut être publié.' }));
      return;
    }
    issuesBox.replaceChildren(h('ul', { class: 'issues tpl-issue-list' }, issues.map((i) => {
      const error = String(i.severity).toLowerCase() === 'error';
      const key = locationKey(i.location);
      const text = (error ? 'Erreur' : 'Attention') + (i.location ? ' — ' + friendlyLocation(i.location) : '') + ' : ' + i.message;
      return h('li', { class: error ? 'error' : 'warning' }, key
        ? h('button', { type: 'button', class: 'tpl-issue-link', 'data-key': key, onclick: () => revealBlock(key), text, title: 'Ouvrir le bloc concerné' })
        : h('span', { text }));
    })));
  }

  // Ouvre un bloc (erreur, ligne masquée) : sélection, volet « Modifier » sur tablette, défilement, focus.
  function revealBlock(key) {
    const block = blockAt(key);
    if (!block) return;
    if (expert) setMode(false);
    selectedRef = block;
    setPane('edit');
    drawBlocks();
    const card = blocksBox.querySelector('.block-card[data-key="' + key + '"]');
    if (card) {
      card.scrollIntoView({ block: 'center' });
      const target = card.querySelector(':scope > .block-body input:not([type="file"]), :scope > .block-body textarea, :scope > .block-body select') || card.querySelector('.block-toggle');
      if (target) target.focus({ preventScroll: true });
    }
  }

  function markBlocks() {
    for (const card of blocksBox.querySelectorAll('.block-card')) {
      const key = card.dataset.key;
      const issues = issuesByBlock.get(key) || [];
      const errors = issues.filter((i) => String(i.severity).toLowerCase() === 'error').length;
      const hidden = hiddenByBlock.get(key) || [];
      card.classList.toggle('has-error', errors > 0);
      card.classList.toggle('has-warning', errors === 0 && issues.length > 0);
      card.classList.toggle('is-hidden', hidden.length > 0);
      const issueBadge = card.querySelector(':scope > .block-head .block-issue');
      if (issueBadge) {
        issueBadge.hidden = issues.length === 0;
        issueBadge.textContent = errors ? plural(errors, 'erreur', 'erreurs') : plural(issues.length, 'remarque', 'remarques');
      }
      const hiddenBadge = card.querySelector(':scope > .block-head .block-hidden');
      if (hiddenBadge) {
        hiddenBadge.hidden = hidden.length === 0;
        hiddenBadge.title = hidden.map((x) => x.reason).join(' ');
      }
      const reason = card.querySelector(':scope > .block-body > .tpl-hidden-reason');
      if (reason) {
        reason.hidden = hidden.length === 0;
        reason.textContent = reasonFor(hidden);
      }
      const box = card.querySelector(':scope > .block-body > .block-issues');
      if (box) box.replaceChildren(...issues.map((i) => h('p', { class: 'block-issue-line ' + (String(i.severity).toLowerCase() === 'error' ? 'error' : 'warning'), text: i.message })));
    }
  }

  // ---------- champs de réglage ----------
  function textInput(obj, key, focusKey, { multiline = false, placeholder = '', label = '' } = {}) {
    const input = h(multiline ? 'textarea' : 'input', { type: multiline ? undefined : 'text', value: obj[key] ?? '', placeholder, 'aria-label': label || undefined, 'data-focus': focusKey });
    if (multiline) input.rows = 2;
    input.addEventListener('input', () => { obj[key] = input.value; commit('type', focusKey); refreshSummaries(); });
    input.addEventListener('focus', () => { state.lastInput = { input, obj, key, focusKey }; });
    return input;
  }

  function numberInput(obj, key, focusKey, min, max, optional = false, label = '') {
    const input = h('input', { type: 'number', min, max, value: obj[key] ?? '', 'aria-label': label || undefined, 'data-focus': focusKey });
    input.addEventListener('input', () => {
      obj[key] = input.value === '' && optional ? null : Number(input.value);
      commit('type', focusKey);
    });
    return input;
  }

  function colorInput(obj, key, focusKey, fallback, label = '') {
    const input = h('input', { type: 'color', value: (obj[key] || fallback || '#333333').toLowerCase(), 'aria-label': label || undefined, 'data-focus': focusKey });
    input.addEventListener('input', () => { obj[key] = input.value.toUpperCase(); commit('type', focusKey); });
    return input;
  }

  function checkbox(obj, key, focusKey, labelText) {
    const input = h('input', { type: 'checkbox', checked: Boolean(obj[key]), 'data-focus': focusKey });
    input.addEventListener('change', () => { obj[key] = input.checked; commit('edit'); });
    return h('label', { class: 'check' }, input, labelText);
  }

  function select(obj, key, focusKey, options, label = '') {
    const el = h('select', { 'aria-label': label || undefined, 'data-focus': focusKey }, Object.entries(options).map(([value, text]) => h('option', { value, text })));
    el.value = obj[key] ?? Object.keys(options)[0];
    el.addEventListener('change', () => { obj[key] = el.value; commit('edit'); });
    return el;
  }

  function field(labelText, control) {
    if (!control.id) control.id = 'tpl-f-' + Math.random().toString(36).slice(2, 9);
    return h('div', { class: 'tpl-field' }, h('label', { for: control.id, text: labelText }), control);
  }

  // Informations de la personne à insérer dans le champ de texte du bloc (dernier champ utilisé).
  function chips(defaultInput) {
    return h('div', { class: 'tpl-chips' },
      h('span', { class: 'muted small-text', text: 'Insérer une information :' }),
      h('div', { class: 'chips' }, FIELDS.map(([key, label]) => h('button', {
        type: 'button', class: 'chip', title: 'Insérer {{' + key + '}}', text: label,
        onclick: (e) => {
          const panel = e.target.closest('.block-body');
          const last = state.lastInput && panel && panel.contains(state.lastInput.input) ? state.lastInput : null;
          const input = last ? last.input : defaultInput;
          const token = '{{' + key + '}}';
          const start = input.selectionStart ?? input.value.length;
          input.value = input.value.slice(0, start) + token + input.value.slice(input.selectionEnd ?? start);
          input.dispatchEvent(new Event('input'));
          input.focus();
          input.setSelectionRange(start + token.length, start + token.length);
        },
      }))));
  }

  // Image choisie sur le PC (référence « asset: ») ou adresse https d'une image déjà en ligne.
  function imageSource(block, key, { maxWidth = 200, maxHeight = 400, label = 'Image' } = {}) {
    const fromPc = /^asset:/.test(block.source || '');
    const picker = imagePicker((img) => {
      block.source = img.source;
      Object.assign(block, fitImage(img.width, img.height, maxWidth, maxHeight));
      drawBlocks();
      commit('edit');
    }, fromPc ? 'Changer d\'image…' : 'Choisir une image sur le PC…');
    const row = fromPc
      ? h('div', { class: 'row' }, h('img', { class: 'thumb', src: '/api/assets/' + block.source.slice('asset:'.length), alt: '' }),
        picker,
        h('button', { type: 'button', class: 'small', onclick: () => { block.source = 'https://'; drawBlocks(); commit('edit'); }, text: 'Utiliser une adresse https' }))
      : h('div', { class: 'stack' }, h('div', { class: 'row' }, picker, h('span', { class: 'muted small-text', text: 'ou l\'adresse d\'une image déjà en ligne :' })),
        textInput(block, 'source', key + ':source', { placeholder: 'https://www.votre-site.fr/image.png', label: 'Adresse de l\'image' }));
    return h('div', { class: 'tpl-field' }, h('span', { class: 'tpl-field-label', text: label }), row);
  }

  // Réglages principaux d'un bloc (les conditions sont dans « Réglages avancés »).
  function blockEditor(block, key) {
    switch (block.type) {
      case 'text': {
        const text = textInput(block, 'text', key + ':text', { multiline: true });
        const customColor = h('input', { type: 'checkbox', checked: Boolean(block.color), 'data-focus': key + ':customColor' });
        const colorBox = h('span', { class: 'row' });
        const drawColor = () => colorBox.replaceChildren(h('label', { class: 'check' }, customColor, 'Couleur personnalisée'), block.color ? colorInput(block, 'color', key + ':color', template.style.textColor, 'Couleur du texte') : '');
        customColor.addEventListener('change', () => { block.color = customColor.checked ? (template.style.textColor || '#333333') : null; drawColor(); commit('edit'); });
        drawColor();
        return [field('Texte', text), chips(text),
          h('div', { class: 'row' }, checkbox(block, 'bold', key + ':bold', 'Gras'), checkbox(block, 'italic', key + ':italic', 'Italique'), checkbox(block, 'useAccentColor', key + ':accent', 'Couleur d\'accent')),
          h('div', { class: 'grid-fields' }, field('Taille (px, vide : celle du modèle)', numberInput(block, 'fontSizePx', key + ':size', 8, 32, true)), colorBox)];
      }
      case 'field': {
        const value = textInput(block, 'value', key + ':value');
        return [h('div', { class: 'grid-fields' }, field('Libellé', textInput(block, 'label', key + ':label')), field('Valeur', value), field('Lien', select(block, 'link', key + ':link', LINK_KINDS))),
          chips(value),
          h('p', { class: 'muted small-text', text: 'La ligne disparaît d\'elle-même quand la valeur est vide pour une personne.' })];
      }
      case 'image':
        return [imageSource(block, key),
          field('Texte alternatif (obligatoire)', textInput(block, 'altText', key + ':alt')),
          h('div', { class: 'grid-fields' }, field('Largeur (px)', numberInput(block, 'widthPx', key + ':w', 1, 600)), field('Hauteur (px)', numberInput(block, 'heightPx', key + ':h', 1, 400)))];
      case 'banner':
        return [imageSource(block, key, { maxWidth: 600, maxHeight: 300, label: 'Image de la bannière' }),
          field('Texte de la bannière (obligatoire)', textInput(block, 'altText', key + ':alt', { placeholder: 'Ex. : Portes ouvertes du 1er au 15 mars' })),
          field('Adresse ouverte au clic (obligatoire)', textInput(block, 'linkUrl', key + ':link', { placeholder: 'https://www.votre-site.fr/evenement' })),
          h('div', { class: 'grid-fields' }, field('Largeur (px, 600 au plus)', numberInput(block, 'widthPx', key + ':w', 50, 600)), field('Hauteur (px)', numberInput(block, 'heightPx', key + ':h', 10, 300))),
          h('p', { class: 'muted small-text', text: 'Le texte de la bannière s\'affiche si l\'image est bloquée et figure dans la version texte. Pour une campagne temporaire, affectez ce modèle avec une période.' })];
      case 'separator':
        return [h('div', { class: 'grid-fields' }, field('Épaisseur (px)', numberInput(block, 'thicknessPx', key + ':t', 1, 4)), field('Couleur', colorInput(block, 'color', key + ':color', template.style.accentColor)))];
      case 'spacer':
        return [field('Hauteur (px)', numberInput(block, 'heightPx', key + ':h', 1, 40))];
      case 'links':
        return [linkItems(block, key, false)];
      case 'social':
        return [linkItems(block, key, true),
          field('Taille des icônes (px)', numberInput(block, 'iconSizePx', key + ':icon', 12, 48)),
          h('p', { class: 'muted small-text', text: 'Sans icône, le réseau s\'affiche en lien texte. Utilisez seulement des icônes que vous avez le droit d\'utiliser.' })];
      case 'disclaimer': {
        const text = textInput(block, 'text', key + ':text', { multiline: true });
        return [field('Texte', text),
          h('div', { class: 'grid-fields' }, field('Taille (px)', numberInput(block, 'fontSizePx', key + ':size', 8, 14)), field('Couleur', colorInput(block, 'color', key + ':color', '#777777')))];
      }
      case 'columns':
        return [columnsSettings(block, key)];
      default:
        return [h('p', { class: 'muted', text: 'Ce type de bloc n\'est pas modifiable dans la console (il est conservé tel quel).' })];
    }
  }

  function linkItems(block, key, social) {
    const box = h('div', { class: 'stack' });
    block.items = block.items || [];
    const draw = () => {
      box.replaceChildren(...block.items.map((item, i) => {
        const placeholder = social ? ((NETWORKS.find(([n]) => n === item.label) || NETWORKS[NETWORKS.length - 1])[1]) : 'https://';
        const label = textInput(item, 'label', key + ':item' + i + ':label', { placeholder: social ? 'Ex. : LinkedIn' : 'Libellé', label: 'Libellé du lien ' + (i + 1) });
        const url = textInput(item, 'url', key + ':item' + i + ':url', { placeholder, label: 'Adresse du lien ' + (i + 1) });
        const row = h('div', { class: 'tpl-link-row' });
        if (social) {
          const preset = h('select', { 'aria-label': 'Réseau ' + (i + 1), 'data-focus': key + ':item' + i + ':network' }, NETWORKS.map(([n]) => h('option', { value: n, text: n })));
          preset.value = NETWORKS.some(([n]) => n === item.label) ? item.label : 'Autre';
          preset.addEventListener('change', () => { if (preset.value !== 'Autre') item.label = preset.value; draw(); commit('edit'); });
          row.append(preset);
        }
        row.append(label, url,
          h('button', { type: 'button', class: 'small danger', 'aria-label': (social ? 'Retirer le réseau ' : 'Retirer le lien ') + (i + 1), title: 'Retirer', onclick: () => { block.items.splice(i, 1); draw(); commit('structure'); }, text: '✕' }));
        if (!social) return row;
        const iconBox = item.iconSource
          ? h('div', { class: 'row' },
            h('img', { class: 'thumb tpl-icon', src: /^asset:/.test(item.iconSource) ? '/api/assets/' + item.iconSource.slice('asset:'.length) : item.iconSource, alt: '' }),
            h('button', { type: 'button', class: 'small', onclick: () => { item.iconSource = null; draw(); commit('edit'); }, text: 'Retirer l\'icône' }))
          : imagePicker((img) => { item.iconSource = img.source; draw(); commit('edit'); }, 'Ajouter une icône (facultatif)…');
        return h('div', { class: 'tpl-social-item' }, row, iconBox);
      }),
      block.items.length < 12
        ? h('button', { type: 'button', class: 'small', onclick: () => { block.items.push(social ? { label: '', url: '', iconSource: null } : { label: '', url: 'https://' }); draw(); commit('structure'); }, text: social ? '+ Ajouter un réseau' : '+ Ajouter un lien' })
        : h('p', { class: 'muted small-text', text: '12 au plus.' }));
    };
    draw();
    return box;
  }

  // Réglages des colonnes (largeur, alignement, espace) ; leurs blocs sont dans la structure.
  function columnsSettings(block, key) {
    block.columns = block.columns || [];
    return h('div', { class: 'stack' },
      h('div', { class: 'tpl-columns-settings' }, block.columns.map((column, c) => h('fieldset', { class: 'tpl-column-settings' },
        h('legend', { text: 'Colonne ' + (c + 1) }),
        h('div', { class: 'grid-fields' },
          field('Largeur (px)', numberInput(column, 'widthPx', key + ':col' + c + ':w', 20, 600, true, 'Largeur de la colonne ' + (c + 1) + ' (vide : automatique)')),
          field('Alignement', select(column, 'verticalAlign', key + ':col' + c + ':align', ALIGNS, 'Alignement vertical de la colonne ' + (c + 1))),
          c < block.columns.length - 1 ? field('Espace à droite (px)', numberInput(column, 'paddingRightPx', key + ':col' + c + ':pad', 0, 40, false, 'Espace après la colonne ' + (c + 1))) : null),
        block.columns.length > 1
          ? h('button', {
            type: 'button', class: 'small danger', title: 'Ses blocs vont dans la colonne voisine',
            onclick: () => {
              const [gone] = block.columns.splice(c, 1);
              block.columns[Math.max(0, c - 1)].blocks.push(...gone.blocks);
              drawBlocks(); commit('structure');
              announce('Colonne retirée ; ses blocs sont dans la colonne ' + Math.max(1, c) + '.');
            },
            text: 'Retirer la colonne ' + (c + 1),
          })
          : null))),
      h('div', { class: 'row' },
        block.columns.length < 3
          ? h('button', { type: 'button', class: 'small', onclick: () => { block.columns.push({ widthPx: null, verticalAlign: 'Top', paddingRightPx: 12, blocks: [] }); drawBlocks(); commit('structure'); }, text: '+ Ajouter une colonne' })
          : null,
        h('span', { class: 'muted small-text', text: 'Largeur vide : automatique. Déplacez les blocs d\'une colonne à l\'autre en les glissant, ou avec les flèches ← → sur la poignée ⠿.' })));
  }

  // Affichage conditionnel (réglage avancé) : « Afficher seulement si le champ … est rempli / vaut … ».
  function visibilityEditor(block, key) {
    block.conditions = block.conditions || [];
    const box = h('div', { class: 'block-visibility' });
    const fieldOptions = (current) => {
      const list = [...FIELDS];
      if (current && !list.some(([k]) => k === current)) list.push([current, current]);
      return list;
    };
    const draw = () => {
      const mode = h('select', { 'aria-label': 'Quand afficher ce bloc', 'data-focus': key + ':visibility' },
        h('option', { value: 'always', text: 'Toujours afficher ce bloc (sauf s\'il est vide)' }),
        h('option', { value: 'if', text: 'Afficher seulement si…' }));
      mode.value = block.conditions.length ? 'if' : 'always';
      mode.addEventListener('change', () => {
        block.conditions.length = 0;
        if (mode.value === 'if') block.conditions.push({ field: 'department', operator: 'EqualsValue', value: '' });
        draw(); commit('edit'); refreshSummaries();
      });
      const rows = block.conditions.map((c, i) => {
        const fieldSel = h('select', { 'aria-label': 'Champ de la condition ' + (i + 1), 'data-focus': key + ':cond' + i + ':field' }, fieldOptions(c.field).map(([k, l]) => h('option', { value: k, text: l })));
        fieldSel.value = c.field;
        fieldSel.addEventListener('change', () => { c.field = fieldSel.value; commit('edit'); });
        const op = h('select', { 'aria-label': 'Comparaison de la condition ' + (i + 1), 'data-focus': key + ':cond' + i + ':op' }, Object.entries(OPERATORS).map(([k, l]) => h('option', { value: k, text: l })));
        op.value = c.operator || 'NotEmpty';
        op.addEventListener('change', () => { c.operator = op.value; if (!/Value$/.test(c.operator)) c.value = null; draw(); commit('edit'); });
        const value = h('input', { type: 'text', value: c.value || '', placeholder: 'Ex. : Ventes', maxlength: '200', 'aria-label': 'Valeur de la condition ' + (i + 1), 'data-focus': key + ':cond' + i + ':value' });
        value.addEventListener('input', () => { c.value = value.value; commit('type', key + ':cond' + i + ':value'); });
        return h('div', { class: 'tpl-condition' },
          h('span', { class: 'muted', text: i === 0 ? 'si' : 'et si' }), fieldSel, op, /Value$/.test(op.value) ? value : null,
          h('button', { type: 'button', class: 'small danger', 'aria-label': 'Retirer la condition ' + (i + 1), onclick: () => { block.conditions.splice(i, 1); draw(); commit('edit'); refreshSummaries(); }, text: '✕' }));
      });
      box.replaceChildren(mode, ...rows,
        block.conditions.length && block.conditions.length < 5
          ? h('button', { type: 'button', class: 'small', onclick: () => { block.conditions.push({ field: 'jobTitle', operator: 'NotEmpty', value: null }); draw(); commit('edit'); }, text: '+ Ajouter une condition (toutes doivent être vraies)' })
          : null);
    };
    draw();
    return box;
  }

  // ---------- structure : liste des blocs (sélection unique, glisser-déposer, clavier) ----------
  function moveBlock(fromList, fromIndex, toList, toIndex) {
    const [block] = fromList.splice(fromIndex, 1);
    if (fromList === toList && toIndex > fromIndex) toIndex -= 1;
    toList.splice(Math.max(0, Math.min(toIndex, toList.length)), 0, block);
    return block;
  }

  function selectBlock(block) {
    selectedRef = block;
    drawBlocks();
  }

  function drawList(container, list, ctx) {
    container.replaceChildren();
    container.ondragover = (e) => {
      if (!drag || list.length || (ctx && drag.block.type === 'columns')) return;
      e.preventDefault(); e.stopPropagation();
      container.classList.add('drop-into');
    };
    container.ondragleave = () => container.classList.remove('drop-into');
    container.ondrop = (e) => {
      container.classList.remove('drop-into');
      if (!drag || list.length || (ctx && drag.block.type === 'columns')) return;
      e.preventDefault(); e.stopPropagation();
      moveBlock(drag.list, drag.index, list, 0);
      drag = null;
      drawBlocks(); commit('structure');
    };
    if (!list.length) {
      container.append(h('p', { class: 'muted small-text tpl-empty-list', text: ctx ? 'Colonne vide : ajoutez un bloc ou glissez-en un ici.' : 'Aucun bloc : ajoutez-en un ci-dessous.' }));
      return;
    }
    list.forEach((block, index) => container.append(blockCard(block, index, list, ctx)));
  }

  function blockCard(block, index, list, ctx) {
    const key = ctx ? (template.blocks.indexOf(ctx.parent) + 1) + '/' + (ctx.column + 1) + '/' + (index + 1) : String(index + 1);
    const isSelected = selectedRef === block;
    const card = h('div', { class: 'block-card' + (isSelected ? ' open selected' : ''), 'data-key': key, 'data-type': block.type, role: 'listitem' });
    const position = (ctx ? 'Colonne ' + (ctx.column + 1) + ', bloc ' : 'Bloc ') + (index + 1);
    const bodyId = 'tpl-block-' + key.replace(/\//g, '-');

    const focusHandle = (b) => {
      const target = [...blocksBox.querySelectorAll('.block-card')].find((el) => el.blockRef === b);
      if (target) target.querySelector('.block-handle').focus();
    };
    const step = (delta) => {
      const to = index + delta;
      if (to < 0 || to >= list.length) return;
      moveBlock(list, index, list, delta > 0 ? to + 1 : to);
      drawBlocks(); commit('structure');
      focusHandle(block);
      announce(blockRole(block) + ' déplacé en position ' + (to + 1) + ' sur ' + list.length + '.');
    };
    const toColumn = (delta) => {
      if (!ctx) return;
      const target = ctx.parent.columns[ctx.column + delta];
      if (!target) return;
      moveBlock(list, index, target.blocks, target.blocks.length);
      drawBlocks(); commit('structure');
      focusHandle(block);
      announce(blockRole(block) + ' déplacé dans la colonne ' + (ctx.column + delta + 1) + '.');
    };

    const handle = h('span', {
      class: 'block-handle', role: 'button', tabindex: '0', draggable: 'true', 'aria-roledescription': 'poignée de déplacement',
      'aria-label': 'Déplacer : ' + position + ' (' + blockRole(block) + '). Flèches haut et bas pour changer de place' + (ctx ? ', gauche et droite pour changer de colonne.' : '.'),
      title: 'Glisser pour déplacer (ou flèches du clavier)', text: '⠿',
    });
    handle.addEventListener('keydown', (e) => {
      const moves = { ArrowUp: () => step(-1), ArrowDown: () => step(1), ArrowLeft: () => toColumn(-1), ArrowRight: () => toColumn(1) };
      if (moves[e.key]) { e.preventDefault(); moves[e.key](); }
    });
    handle.addEventListener('dragstart', (e) => {
      e.stopPropagation();
      drag = { block, list, index };
      e.dataTransfer.effectAllowed = 'move';
      e.dataTransfer.setData('text/plain', blockRole(block));
      if (e.dataTransfer.setDragImage) e.dataTransfer.setDragImage(card, 16, 16);
      card.classList.add('dragging');
    });
    handle.addEventListener('dragend', () => {
      card.classList.remove('dragging');
      drag = null;
      for (const el of blocksBox.querySelectorAll('.drop-before, .drop-after, .drop-into')) el.classList.remove('drop-before', 'drop-after', 'drop-into');
    });
    card.addEventListener('dragstart', (e) => { if (e.target !== handle) e.stopPropagation(); });
    card.addEventListener('dragover', (e) => {
      if (!drag || drag.block === block || (ctx && drag.block.type === 'columns')) return;
      if (drag.block.type === 'columns' && drag.block.columns && drag.block.columns.some((c) => c.blocks === list)) return;
      e.preventDefault(); e.stopPropagation();
      const rect = card.getBoundingClientRect();
      const after = e.clientY > rect.top + rect.height / 2;
      card.classList.toggle('drop-after', after);
      card.classList.toggle('drop-before', !after);
    });
    card.addEventListener('dragleave', () => card.classList.remove('drop-before', 'drop-after'));
    card.addEventListener('drop', (e) => {
      if (!drag || drag.block === block || (ctx && drag.block.type === 'columns')) return;
      e.preventDefault(); e.stopPropagation();
      const after = card.classList.contains('drop-after');
      card.classList.remove('drop-before', 'drop-after');
      const moved = moveBlock(drag.list, drag.index, list, index + (after ? 1 : 0));
      drag = null;
      drawBlocks(); commit('structure');
      announce(blockRole(moved) + ' déplacé.');
    });

    const conditional = block.conditions && block.conditions.length > 0;
    const toggle = h('button', { type: 'button', class: 'block-toggle', 'aria-expanded': String(isSelected), 'aria-controls': isSelected ? bodyId : undefined },
      h('span', { class: 'block-icon', 'aria-hidden': 'true', text: blockIcon(block) }),
      h('span', { class: 'block-type', text: blockRole(block) }),
      h('span', { class: 'block-summary muted', text: summary(block) }),
      conditional ? h('span', { class: 'pill info', text: 'Sous condition' }) : null,
      h('span', { class: 'pill warning block-hidden', hidden: true, text: 'Masqué' }),
      h('span', { class: 'pill danger block-issue', hidden: true }));
    toggle.addEventListener('click', () => {
      selectBlock(isSelected ? null : block);
      const again = [...blocksBox.querySelectorAll('.block-card')].find((el) => el.blockRef === block);
      if (again) again.querySelector('.block-toggle').focus();
    });

    const actions = h('div', { class: 'row block-actions' },
      h('button', { type: 'button', class: 'small', 'aria-label': 'Monter : ' + position, title: 'Monter', disabled: index === 0, onclick: () => step(-1), text: '↑' }),
      h('button', { type: 'button', class: 'small', 'aria-label': 'Descendre : ' + position, title: 'Descendre', disabled: index === list.length - 1, onclick: () => step(1), text: '↓' }),
      h('button', {
        type: 'button', class: 'small', 'aria-label': 'Dupliquer : ' + position, title: 'Dupliquer',
        onclick: () => {
          const copy = clone(block);
          list.splice(index + 1, 0, copy);
          selectedRef = copy;
          drawBlocks(); commit('structure');
          focusHandle(copy);
          announce(blockRole(block) + ' dupliqué.');
        },
        text: '⧉',
      }),
      h('button', {
        type: 'button', class: 'small danger', 'aria-label': 'Supprimer : ' + position, title: 'Supprimer',
        onclick: () => {
          list.splice(index, 1);
          if (selectedRef === block || (block.type === 'columns' && keyOf(selectedRef) === null)) selectedRef = null;
          drawBlocks(); commit('structure');
          removedNotice.replaceChildren(h('div', { class: 'tpl-undo', role: 'status' },
            h('span', { text: '« ' + blockRole(block) + ' » supprimé.' }),
            h('button', { type: 'button', class: 'small', onclick: () => { undo(); removedNotice.replaceChildren(); }, text: 'Annuler la suppression' })));
        },
        text: '✕',
      }));

    card.append(h('div', { class: 'block-head' }, handle, toggle, actions));
    if (isSelected) {
      const body = h('div', { class: 'block-body', id: bodyId, role: 'group', 'aria-label': 'Réglages : ' + blockRole(block) },
        h('p', { class: 'tpl-hidden-reason', hidden: true }),
        ...blockEditor(block, key),
        block.type === 'columns' ? null : h('details', { class: 'block-advanced', open: conditional || undefined },
          h('summary', { text: 'Réglages avancés : affichage sous condition' + (block.type === 'image' ? ', lien' : '') }),
          block.type === 'image' ? field('Lien au clic (facultatif)', textInput(block, 'linkUrl', key + ':link', { placeholder: 'https://' })) : null,
          visibilityEditor(block, key)),
        h('div', { class: 'block-issues' }));
      card.append(body);
    }
    if (block.type === 'columns') {
      block.columns = block.columns || [];
      card.append(h('div', { class: 'tpl-columns' }, block.columns.map((column, c) => {
        column.blocks = column.blocks || [];
        const inner = h('div', { class: 'block-list', 'data-depth': '1', role: 'list', 'aria-label': 'Colonne ' + (c + 1) });
        drawList(inner, column.blocks, { parent: block, column: c });
        return h('section', { class: 'tpl-column', 'aria-label': 'Colonne ' + (c + 1) },
          h('div', { class: 'tpl-column-head' }, h('strong', { text: 'Colonne ' + (c + 1) })),
          inner,
          addSelect((type) => { const b = newBlock(type); column.blocks.push(b); selectedRef = b; drawBlocks(); commit('structure'); }));
      })));
    }
    card.blockRef = block;
    return card;
  }

  function addSelect(onAdd) {
    const el = h('select', { class: 'tpl-add-select', 'aria-label': 'Ajouter un bloc dans cette colonne' },
      h('option', { value: '', text: '+ Ajouter dans cette colonne…' }),
      Object.entries(BLOCKS).filter(([t]) => t !== 'columns').map(([value, info]) => h('option', { value, text: info.label })));
    el.addEventListener('change', () => { if (el.value) onAdd(el.value); el.value = ''; });
    return el;
  }

  // Met à jour les résumés et les noms des blocs pendant la saisie (sans reconstruire les champs).
  function refreshSummaries() {
    for (const card of blocksBox.querySelectorAll('.block-card')) {
      const block = card.blockRef;
      if (!block) continue;
      const type = card.querySelector(':scope > .block-head .block-type');
      const sum = card.querySelector(':scope > .block-head .block-summary');
      if (type) type.textContent = blockRole(block);
      if (sum) sum.textContent = summary(block);
    }
  }

  function drawBlocks() {
    const scroll = window.scrollY;
    drawList(blocksBox, template.blocks, null);
    markBlocks();
    window.scrollTo(0, scroll);
  }

  const palette = h('div', { class: 'tpl-palette', role: 'group', 'aria-label': 'Ajouter un bloc' },
    Object.entries(BLOCKS).map(([type, info]) => h('button', {
      type: 'button', class: 'tpl-palette-item', 'data-add': type, title: info.help,
      onclick: () => {
        const block = newBlock(type);
        template.blocks.push(block);
        selectedRef = block;
        removedNotice.replaceChildren();
        drawBlocks(); commit('structure');
        const card = [...blocksBox.querySelectorAll(':scope > .block-card')].pop();
        if (card) {
          card.scrollIntoView({ block: 'nearest' });
          const first = card.querySelector('.block-body textarea, .block-body input:not([type="file"])');
          (first || card.querySelector('.block-toggle')).focus({ preventScroll: true });
        }
        announce(info.label + ' ajouté en fin de signature, réglages ouverts.');
      },
    }, h('span', { class: 'tpl-palette-icon', 'aria-hidden': 'true', text: info.icon }), h('span', { text: info.label }))));

  // ---------- réglages généraux : nom, police, tailles, couleurs ----------
  const nameError = h('p', { class: 'field-error', role: 'alert', hidden: true });
  let nameInput;
  function drawGeneral() {
    nameInput = h('input', { type: 'text', id: 'tpl-name', value: template.name, maxlength: '80', 'data-focus': 'name', 'aria-describedby': 'tpl-name-help' });
    nameInput.addEventListener('input', () => {
      template.name = nameInput.value;
      titleText.textContent = nameInput.value || 'Sans nom';
      nameError.hidden = true;
      nameInput.removeAttribute('aria-invalid');
      commit('type', 'name');
    });
    const fontSelect = h('select', { 'data-focus': 'style:font' }, FONTS.map((f) => h('option', { value: f, text: f.split(',')[0] })));
    if (template.style.fontFamily && !FONTS.includes(template.style.fontFamily)) fontSelect.append(h('option', { value: template.style.fontFamily, text: template.style.fontFamily.split(',')[0] }));
    fontSelect.value = template.style.fontFamily || FONTS[0];
    fontSelect.addEventListener('change', () => { template.style.fontFamily = fontSelect.value; commit('edit'); });
    // Type : signature complète, ou complément ajouté sous la signature que chaque personne a écrite dans Outlook.
    const complement = template.placement === 'AppendToPersonal';
    const typeChoice = (value, label, help) => {
      const radio = h('input', { type: 'radio', name: 'tpl-placement', value, id: 'tpl-placement-' + value, checked: (template.placement || 'Replace') === value, 'data-focus': 'placement' });
      radio.addEventListener('change', () => {
        template.placement = value;
        if (value === 'Replace') template.removeImages = [];
        drawGeneral();
        commit('edit');
        const again = document.getElementById('tpl-placement-' + value);
        if (again) again.focus();
      });
      return h('label', { class: 'tpl-placement-option' + ((template.placement || 'Replace') === value ? ' selected' : ''), for: radio.id },
        radio, h('span', {}, h('strong', { text: label }), h('span', { class: 'muted small-text', text: help })));
    };
    const removed = Array.isArray(template.removeImages) ? template.removeImages : [];
    const removedList = h('ul', { class: 'tpl-removed-images', id: 'tpl-removed-images' }, removed.map((name) => h('li', {},
      h('img', { src: '/api/assets/' + encodeURIComponent(name), alt: 'Image à retirer', class: 'tpl-removed-thumb' }),
      h('button', { type: 'button', class: 'small', 'aria-label': 'Ne plus retirer cette image', text: 'Ne plus la retirer', onclick: () => { template.removeImages = removed.filter((n) => n !== name); drawGeneral(); commit('edit'); } }))));
    const removedBox = complement ? h('div', { class: 'tpl-field tpl-removed', id: 'tpl-removed' },
      h('p', { class: 'tpl-field-title', text: 'Images à retirer de la signature des personnes (facultatif)' }),
      h('p', { class: 'field-help', text: 'Par exemple l\'ancien logo que chacun a recopié dans sa signature : déposez le fichier d\'origine. Le poste le retire quand il le reconnaît (même si Outlook l\'a réenregistré ou redimensionné). Le texte de leur signature n\'est jamais modifié.' }),
      removed.length ? removedList : null,
      removed.length < 10 ? imagePicker((img) => {
        const name = String(img.source || '').replace(/^asset:/, '');
        if (!name || removed.includes(name)) return;
        template.removeImages = [...removed, name];
        drawGeneral();
        commit('edit');
      }, removed.length ? 'Ajouter une autre image à retirer…' : 'Choisir l\'image à retirer…') : null) : null;
    generalBox.replaceChildren(
      h('fieldset', { class: 'tpl-placement', id: 'tpl-placement' },
        h('legend', { text: 'Type de signature' }),
        typeChoice('Replace', 'Signature complète', 'L\'outil installe toute la signature, remplie avec l\'annuaire (nom, fonction, coordonnées).'),
        typeChoice('AppendToPersonal', 'Complément sous la signature de chacun', 'Chaque personne garde la signature qu\'elle a écrite dans Outlook ; l\'outil ajoute seulement ces blocs dessous (bannière, logo…).')),
      removedBox || '',
      h('div', { class: 'tpl-field' }, h('label', { for: 'tpl-name', text: 'Nom du modèle' }), nameInput,
        h('p', { class: 'field-help', id: 'tpl-name-help', text: 'Sert à le retrouver dans le catalogue et les affectations ; n\'apparaît pas dans la signature.' }), nameError),
      h('div', { class: 'grid-fields tpl-style-grid' },
        field('Police', fontSelect),
        field('Taille du texte (px)', numberInput(template.style, 'fontSizePx', 'style:size', 8, 24)),
        field('Texte', colorInput(template.style, 'textColor', 'style:text', '#333333')),
        field('Accent', colorInput(template.style, 'accentColor', 'style:accent', '#0B5394')),
        field('Liens', colorInput(template.style, 'linkColor', 'style:links', '#0B5394'))));
  }

  // ---------- mode expert (HTML), dans les réglages avancés ----------
  const htmlInput = h('textarea', { id: 'expert-html', class: 'code-input', rows: '18', spellcheck: 'false', 'data-focus': 'expert:html' });
  htmlInput.addEventListener('input', () => { template.customHtml = htmlInput.value; commit('type', 'expert:html'); });
  const textVersion = h('textarea', { id: 'expert-text', rows: '5', placeholder: 'Facultatif : sinon déduite du HTML.', 'data-focus': 'expert:text' });
  textVersion.addEventListener('input', () => { template.customText = textVersion.value; commit('type', 'expert:text'); });
  const expertPane = h('div', { class: 'stack tpl-expert' },
    h('p', { class: 'muted small-text', text: 'Les informations s\'écrivent {{displayName}}, {{jobTitle|Collaborateur}}… Le HTML est nettoyé avant envoi : scripts, formulaires, cadres et feuilles de style sont retirés (signalé dans « Vérifications »). Préférez des tableaux et des styles en ligne.' }),
    h('div', {}, h('label', { for: 'expert-html', text: 'Code HTML' }), htmlInput),
    h('div', {}, h('label', { for: 'expert-text', text: 'Version texte' }), textVersion),
    h('div', { class: 'row' },
      imagePicker((img) => {
        const size = fitImage(img.width, img.height);
        const tag = '<img src="' + img.source + '" alt="Logo" width="' + size.widthPx + '" height="' + size.heightPx + '" style="display:block;border:0">';
        const start = htmlInput.selectionStart ?? htmlInput.value.length;
        htmlInput.value = htmlInput.value.slice(0, start) + tag + htmlInput.value.slice(htmlInput.selectionEnd ?? start);
        template.customHtml = htmlInput.value;
        commit('edit');
      }, 'Insérer une image du PC…'),
      h('button', { type: 'button', onclick: () => startFromBlocks(true), text: 'Repartir des blocs' })));
  const simpleButton = h('button', { type: 'button', class: 'tab', role: 'tab', onclick: () => setMode(false), text: 'Éditeur simple (blocs)' });
  const expertButton = h('button', { type: 'button', class: 'tab', role: 'tab', onclick: () => setMode(true), text: 'Expert (HTML)' });
  const modeBar = h('div', { class: 'tabs', role: 'tablist', 'aria-label': 'Mode d\'édition' }, simpleButton, expertButton);
  const advanced = h('details', { class: 'card tpl-advanced', id: 'tpl-advanced' },
    h('summary', {}, h('strong', { text: 'Réglages avancés' }), h('span', { class: 'muted small-text', text: ' — HTML écrit à la main (mode expert)' })),
    h('div', { class: 'stack' }, modeBar, expertPane));

  function formatHtml(html) {
    return html.replace(/(<(?:table|tr|td)\b[^>]*>|<\/table>)/g, '\n$1').replace(/(<\/tr>)/g, '$1\n').replace(/\n{2,}/g, '\n').trim();
  }

  async function startFromBlocks(replace) {
    if (!replace && template.customHtml) return;
    const r = await api('POST', '/api/templates/expert-start', { ...template, customHtml: null, customText: null });
    if (!r.ok) { notify((r.data && r.data.message) || 'Impossible de partir des blocs.', { kind: 'error' }); template.customHtml = template.customHtml || '<p>{{displayName}}</p>'; } else { template.customHtml = formatHtml(r.data.html); }
    htmlInput.value = template.customHtml;
    commit('edit');
  }

  const structureCard = h('section', { class: 'card stack tpl-structure', 'aria-labelledby': 'tpl-structure-title' },
    h('div', { class: 'tpl-structure-head' },
      h('h2', { id: 'tpl-structure-title', text: 'Structure de la signature' }),
      h('p', { class: 'muted small-text', text: 'Cliquez sur un bloc pour ouvrir ses réglages. Pour changer l\'ordre : glissez la poignée ⠿, ou placez-vous dessus et utilisez les flèches du clavier.' })),
    blocksBox,
    removedNotice,
    h('div', {}, h('h3', { class: 'tpl-add-title', text: 'Ajouter un bloc' }), palette));
  const generalCard = h('section', { class: 'card stack', 'aria-labelledby': 'tpl-general-title' }, h('h2', { id: 'tpl-general-title', text: 'Type, nom, police et couleurs' }), generalBox);

  function applyMode() {
    structureCard.hidden = expert;
    expertPane.hidden = !expert;
    simpleButton.setAttribute('aria-selected', String(!expert));
    expertButton.setAttribute('aria-selected', String(expert));
    if (expert) advanced.open = true;
    htmlInput.value = template.customHtml || '';
    textVersion.value = template.customText || '';
  }

  function setMode(next) {
    if (next === expert) return;
    expert = next;
    if (expert) {
      applyMode();
      startFromBlocks(false);
    } else {
      template.customHtml = null;
      template.customText = null;
      applyMode();
      notify('Éditeur simple : le HTML écrit à la main est abandonné (Ctrl+Z pour revenir en arrière).', { kind: 'info' });
      commit('structure');
    }
    drawHidden();
  }

  // ---------- volet « Aperçu » ----------
  const previewSearch = h('input', { type: 'search', id: 'tpl-preview-search', placeholder: 'Chercher dans l\'annuaire…', 'aria-label': 'Chercher une personne de l\'annuaire pour l\'aperçu' });
  const previewSelect = h('select', { id: 'tpl-preview-for' });
  function drawPersonOptions() {
    const q = fold(previewSearch.value.trim());
    let matches = q ? people.filter((p) => fold(personName(p) + ' ' + p.email).includes(q)) : people;
    const total = matches.length;
    matches = matches.slice(0, MAX_PERSON_OPTIONS);
    const found = matches;
    const currentPerson = previewFor.startsWith('p:') ? people.find((p) => 'p:' + p.id === previewFor) : null;
    if (currentPerson && !matches.includes(currentPerson)) matches = [...matches, currentPerson];
    previewSelect.replaceChildren(
      h('optgroup', { label: 'Profils d\'essai' }, TEST_PROFILES.map(([v, l]) => h('option', { value: 'essai:' + v, text: 'Profil d\'essai : ' + l }))),
      h('optgroup', { label: q ? 'Annuaire (' + total + ' résultat' + (total > 1 ? 's' : '') + ')' : 'Annuaire' },
        matches.map((p) => h('option', { value: 'p:' + p.id, text: personName(p) + (p.kind === 'SharedMailbox' ? ' (boîte partagée)' : '') }))));
    previewSelect.value = previewFor;
    return found;
  }
  // Recherche : la première personne trouvée devient la personne de l'aperçu.
  previewSearch.addEventListener('input', () => {
    const found = drawPersonOptions();
    if (previewSearch.value.trim() && found.length && 'p:' + found[0].id !== previewFor) {
      previewFor = 'p:' + found[0].id;
      previewSelect.value = previewFor;
      refreshPreview();
    }
  });
  previewSelect.addEventListener('change', () => { previewFor = previewSelect.value; lastPreview = null; refreshPreview(); });
  drawPersonOptions();

  const modeButtons = {};
  const previewModes = h('div', { class: 'tabs tpl-preview-modes', role: 'tablist', 'aria-label': 'Format de l\'aperçu' },
    [['desktop', 'Ordinateur'], ['phone', 'Téléphone'], ['text', 'Version texte']].map(([mode, label]) => {
      modeButtons[mode] = h('button', {
        type: 'button', class: 'tab', role: 'tab', 'aria-selected': String(mode === previewMode), 'data-preview-mode': mode, text: label,
        onclick: () => {
          previewMode = mode;
          for (const [m, b] of Object.entries(modeButtons)) b.setAttribute('aria-selected', String(m === mode));
          drawPreview();
        },
      });
      return modeButtons[mode];
    }));

  const previewCard = h('section', { class: 'card stack tpl-preview-card', 'aria-labelledby': 'tpl-preview-title' },
    h('h2', { id: 'tpl-preview-title', class: 'tpl-sr-only', text: 'Aperçu' }),
    h('div', { class: 'tpl-preview-for' },
      h('label', { for: 'tpl-preview-for', text: 'Aperçu pour…' }),
      h('div', { class: 'tpl-preview-pick' }, previewSelect, previewSearch)),
    previewModes, previewBox, hiddenSummary,
    h('p', { class: 'muted small-text', text: 'C\'est la signature exacte qui sera envoyée, informations par défaut comprises (le texte « Bonjour… » sert seulement à la situer).' }));
  const checksCard = h('section', { class: 'card stack', id: 'tpl-checks', 'aria-labelledby': 'tpl-checks-title' }, h('h2', { id: 'tpl-checks-title', text: 'Vérifications' }), issuesBox);

  // ---------- volets « Modifier / Aperçu » (tablette) ----------
  const editTab = h('button', { type: 'button', class: 'tab', role: 'tab', id: 'tpl-tab-edit', 'aria-controls': 'tpl-edit-pane', 'aria-selected': 'true', onclick: () => setPane('edit', true), text: 'Modifier' });
  const previewTab = h('button', { type: 'button', class: 'tab', role: 'tab', id: 'tpl-tab-preview', 'aria-controls': 'tpl-preview-pane', 'aria-selected': 'false', onclick: () => setPane('preview', true), text: 'Aperçu' });
  const paneTabs = h('div', { class: 'tabs tpl-pane-tabs', role: 'tablist', 'aria-label': 'Modifier ou voir l\'aperçu' }, editTab, previewTab);
  paneTabs.addEventListener('keydown', (e) => {
    if (e.key === 'ArrowRight' || e.key === 'ArrowLeft') { e.preventDefault(); setPane(pane === 'edit' ? 'preview' : 'edit', true); (pane === 'edit' ? editTab : previewTab).focus(); }
  });

  function setPane(next, fromTab = false) {
    pane = next;
    root.dataset.pane = next;
    editTab.setAttribute('aria-selected', String(next === 'edit'));
    previewTab.setAttribute('aria-selected', String(next === 'preview'));
    if (next === 'preview') { refreshPreview(); return; }
    if (fromTab && selectedRef) {
      const card = [...blocksBox.querySelectorAll('.block-card')].find((el) => el.blockRef === selectedRef);
      if (card) card.scrollIntoView({ block: 'center' });
    }
  }

  // ---------- usage du modèle : qui est touché, étape suivante ----------
  async function loadUsage() {
    if (isNew || !template.id) return;
    const r = await api('GET', '/api/templates/' + encodeURIComponent(template.id) + '/usage');
    if (r.ok) usage = r.data;
    drawImpact();
    updateDirty();
  }

  function assignButton(primary, id) {
    return h('button', {
      type: 'button', class: primary ? 'primary' : '', id,
      onclick: () => goWithReturn(routeHref('rules', null, { nouvelle: 1, modele: template.id })), text: 'Affecter cette signature',
    });
  }

  function drawImpact() {
    if (isNew) {
      impactBox.replaceChildren(h('p', { class: 'muted small-text', text: 'Nouveau modèle : il sera créé à votre premier « Enregistrer ». Vous pourrez ensuite l\'affecter à un groupe ou à des personnes.' }));
      return;
    }
    if (!usage) { impactBox.replaceChildren(); return; }
    const rules = usage.rules || [];
    if (!rules.length) {
      impactBox.replaceChildren(h('div', { class: 'tpl-impact-row' },
        h('p', { text: 'Ce modèle n\'est affecté à personne : vos modifications n\'ont aucun effet tant qu\'il n\'est pas affecté.' }), assignButton(false, 'tpl-impact-assign')));
      return;
    }
    const sentence = impactSentence(usage);
    impactBox.replaceChildren(
      h('p', {}, h('strong', { text: 'Modèle utilisé. ' }), sentence),
      h('ul', { class: 'tpl-impact-rules' }, rules.map((r) => h('li', {},
        contextLink({ href: routeHref('rules', null, { regle: r.id }), text: 'Affectation « ' + r.name + ' »' }),
        h('span', { class: 'muted', text: ' — ' + ruleSentence(r, usage.today) + (r.persons > 0 || !r.validFrom || r.validFrom <= usage.today ? ' · ' + plural(r.persons, 'bénéficiaire', 'bénéficiaires') + ' aujourd\'hui' : '') })))),
      h('div', { class: 'row' },
        usage.persons > 0 ? contextLink({ href: '#/result/template:' + encodeURIComponent(template.id), className: 'btn-link', text: 'Voir les ' + plural(usage.persons, 'bénéficiaire', 'bénéficiaires') }) : null,
        assignButton(false, 'tpl-impact-assign')));
  }

  function showNext({ created, errors }) {
    const parts = [h('p', {}, h('strong', { text: created ? 'Modèle « ' + template.name + ' » créé.' : 'Modèle enregistré.' }))];
    if (errors && errors > 0) parts.push(h('p', { class: 'small-text', text: 'Attention : ' + plural(errors, 'erreur empêchera', 'erreurs empêcheront') + ' la publication (voir « Vérifications »).' }));
    const used = usage && ((usage.rules || []).length > 0);
    if (used) {
      const sentence = impactSentence(usage);
      if (sentence) parts.push(h('p', { class: 'small-text', text: sentence + ' Pour l\'envoyer aux postes : « Publier », en haut à droite.' }));
    } else {
      parts.push(h('p', { class: 'small-text', text: 'Étape suivante : choisir qui reçoit cette signature (un groupe, des personnes, avec ou sans période).' }));
    }
    parts.push(h('div', { class: 'row' }, assignButton(!used, 'tpl-assign'),
      used && usage.persons > 0 ? contextLink({ href: '#/result/template:' + encodeURIComponent(template.id), className: 'btn-link', text: 'Voir les bénéficiaires' }) : null));
    nextBox.replaceChildren(...parts);
    nextBox.hidden = false;
    // Modèle affecté à personne : l'étape suivante remplace l'encadré d'utilisation (même bouton).
    impactBox.hidden = !used;
  }

  // ---------- enregistrement ----------
  let saving = false;
  function showSaveError(message) {
    saveError.replaceChildren(h('p', { text: message }));
    saveError.hidden = false;
  }

  // Renvoie { ok, message } (bouton, Ctrl+S, « Publier » et changement d'écran) ; en cas d'échec, la saisie reste à l'écran.
  async function save({ fromGuard = false } = {}) {
    if (saving) return { ok: false, message: 'Enregistrement déjà en cours.' };
    saveError.hidden = true;
    if (!template.name || !template.name.trim()) {
      const message = 'Donnez un nom au modèle (champ « Nom du modèle », en haut à gauche).';
      nameError.textContent = 'Donnez un nom au modèle.';
      nameError.hidden = false;
      nameInput.setAttribute('aria-invalid', 'true');
      showSaveError(message);
      setPane('edit');
      if (!fromGuard) nameInput.focus();
      return { ok: false, message: 'Modèle non enregistré : ' + message };
    }
    saving = true;
    saveButton.disabled = true;
    try {
      const body = JSON.parse(snap());
      const r = isNew
        ? await api('POST', '/api/templates', { name: template.name, template: body })
        : await api('PUT', '/api/templates/' + encodeURIComponent(template.id), { ...body, id: template.id });
      if (!r.ok) {
        const message = (r.data && r.data.message) || 'la console n\'a pas pu enregistrer le modèle.';
        showSaveError('Modèle non enregistré : ' + message + ' Vos modifications sont toujours à l\'écran.');
        return { ok: false, message: 'Modèle non enregistré : ' + message };
      }
      if (isNew) {
        const created = r.data;
        template.id = created.id;
        template.name = created.name;
        isNew = false;
        savedSnap = snap();
        current = savedSnap;
        updateDirty();
        await refreshStatus();
        notify('Modèle « ' + created.name + ' » créé.', { kind: 'success' });
        if (!fromGuard) {
          afterSave = { id: created.id, created: true };
          location.hash = '#/templates/' + encodeURIComponent(created.id);
        } else {
          history.replaceState(null, '', '#/templates/' + encodeURIComponent(created.id));
        }
        return { ok: true };
      }
      savedSnap = snap();
      updateDirty();
      const errors = (r.data.issues || []).filter((i) => String(i.severity).toLowerCase() === 'error').length;
      await refreshStatus();
      await loadUsage();
      showNext({ created: false, errors });
      notify(errors ? 'Modèle enregistré, mais ' + plural(errors, 'erreur empêchera', 'erreurs empêcheront') + ' la publication.' : 'Modèle enregistré.', { kind: errors ? 'warning' : 'success' });
      return { ok: true };
    } finally {
      saving = false;
      saveButton.disabled = false;
    }
  }

  setLeaveGuard(() => {
    if (!isDirty()) return null;
    return isNew
      ? 'Le nouveau modèle « ' + (template.name || 'sans nom') + ' » n\'est pas encore enregistré : si vous quittez sans enregistrer, il ne sera pas créé.'
      : 'Vos modifications du modèle « ' + template.name + ' » ne sont pas enregistrées.';
  }, { save: () => save({ fromGuard: true }) });

  // ---------- assemblage ----------
  function redrawAll() {
    titleText.textContent = template.name || 'Sans nom';
    drawGeneral();
    drawBlocks();
    applyMode();
    drawImpact();
    updateDirty();
    updateHistoryButtons();
  }

  const editPane = h('div', { class: 'tpl-edit-pane stack', id: 'tpl-edit-pane', role: 'region', 'aria-label': 'Modifier le modèle' }, generalCard, structureCard, advanced);
  const previewPane = h('div', { class: 'tpl-preview-pane stack', id: 'tpl-preview-pane', role: 'region', 'aria-label': 'Aperçu de la signature' }, previewCard, checksCard);
  root.append(
    h('div', { class: 'tpl-editor-head' },
      h('div', { class: 'tpl-editor-title' },
        h('h1', {}, isNew ? 'Nouveau modèle « ' : 'Modifier le modèle « ', titleText, ' »'),
        stateHolder),
      h('div', { class: 'row tpl-editor-actions' }, dirtyBadge, undoButton, redoButton, saveButton)),
    saveError,
    nextBox,
    impactBox,
    paneTabs,
    h('div', { class: 'tpl-layout2' }, editPane, previewPane),
    live);
  main.replaceChildren(root);
  redrawAll();
  if (justSaved) {
    await loadUsage();
    showNext({ created: true, errors: 0 });
  }
  activeEditor = { isActive: () => document.body.contains(root), save: () => save(), undo, redo };
  refreshPreview();
}
