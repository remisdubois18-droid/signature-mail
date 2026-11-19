import { FIELDS, FONTS, LINK_KINDS, state, h, api, toast, debounce, fitImage, imagePicker, previewFrame, personName, refreshStatus, showAssets } from './core.js';

// Écran « Modèles » : liste (miniatures, usage, dupliquer, renommer, supprimer) et éditeur de blocs.
// Règle de sécurité de la console : aucune donnée insérée par innerHTML ; le HTML des signatures (rendu et assaini
// par le serveur) n'est affiché que dans des iframes « sandbox » sans script.

// Types de blocs proposés à l'éditeur (libellé, symbole, aide courte).
const BLOCKS = {
  text: { label: 'Texte', icon: 'T', help: 'Nom, fonction, phrase libre…' },
  field: { label: 'Ligne d\'information', icon: '☎', help: '« Tél. : 01 23… », masquée si vide' },
  image: { label: 'Image / logo', icon: '▣', help: 'Logo choisi sur le PC' },
  columns: { label: 'Colonnes', icon: '▥', help: 'Logo à gauche, texte à droite…' },
  social: { label: 'Réseaux sociaux', icon: '#', help: 'LinkedIn, Facebook…' },
  banner: { label: 'Bannière', icon: '▭', help: 'Image cliquable de campagne' },
  links: { label: 'Liens', icon: '🔗', help: 'Site web, prise de rendez-vous…' },
  separator: { label: 'Séparateur', icon: '—', help: 'Trait horizontal' },
  spacer: { label: 'Espace', icon: '↕', help: 'Espace vertical' },
  disclaimer: { label: 'Mentions légales', icon: '§', help: 'Petit texte en bas' },
};

const OPERATORS = { NotEmpty: 'est rempli', Empty: 'est vide', EqualsValue: 'vaut', NotEqualsValue: 'ne vaut pas' };
const ALIGNS = { Top: 'En haut', Middle: 'Au milieu', Bottom: 'En bas' };
const NETWORKS = [
  ['LinkedIn', 'https://www.linkedin.com/company/…'], ['Facebook', 'https://www.facebook.com/…'], ['Instagram', 'https://www.instagram.com/…'],
  ['X (Twitter)', 'https://x.com/…'], ['YouTube', 'https://www.youtube.com/@…'], ['TikTok', 'https://www.tiktok.com/@…'], ['Autre', 'https://…'],
];
const PHONE_WIDTH = 360;

const blockLabel = (type) => (BLOCKS[type] ? BLOCKS[type].label : type);
const clone = (value) => JSON.parse(JSON.stringify(value));

// ======================= liste des modèles =======================

export async function renderTemplates(main, id) {
  if (id) {
    await renderTemplateEditor(main, id);
    return;
  }

  const res = await api('GET', '/api/templates/overview');
  const templates = res.ok && Array.isArray(res.data) ? res.data : [];
  const grid = h('div', { class: 'tpl-grid' }, templates.map((t) => templateCard(t)));

  main.replaceChildren(
    h('div', { class: 'page-head' },
      h('div', {},
        h('h1', { text: 'Modèles de signature' }),
        h('p', { class: 'muted', text: 'Un modèle décrit la mise en page ; les informations de chaque personne viennent de l\'annuaire. Les règles décident qui reçoit quel modèle.' })),
      h('button', { type: 'button', class: 'primary', onclick: () => createTemplate(null, 'Nouveau modèle'), text: 'Nouveau modèle' })),
    templates.length ? grid : h('p', { class: 'empty', text: 'Aucun modèle pour l\'instant : cliquez sur « Nouveau modèle ».' }));
}

function usageText(t) {
  const rules = t.rules || [];
  const ruleText = rules.length === 0
    ? 'Utilisé par aucune règle'
    : 'Utilisé par ' + (rules.length === 1 ? 'la règle « ' + rules[0].name + ' »' : rules.length + ' règles');
  const persons = t.persons + (t.persons > 1 ? ' personnes' : ' personne') + ' aujourd\'hui';
  return ruleText + ' · ' + persons;
}

function thumbnail(t) {
  if (!t.thumbnail) {
    return h('div', { class: 'tpl-thumb tpl-thumb-empty' },
      h('span', { text: t.errors ? 'Aperçu indisponible : ' + t.errors + ' erreur(s) à corriger' : 'Aperçu indisponible' }));
  }
  const doc = '<!doctype html><html><head><meta charset="utf-8"></head><body style="margin:10px;background:#fff">' + showAssets(t.thumbnail) + '</body></html>';
  // Miniature : aucun script possible (sandbox sans « allow-scripts »), non focalisable, ignorée par les lecteurs d'écran.
  return h('div', { class: 'tpl-thumb', 'aria-hidden': 'true' },
    h('iframe', { sandbox: 'allow-same-origin', srcdoc: doc, tabindex: '-1', title: 'Miniature de ' + t.name, loading: 'lazy' }));
}

function templateCard(t) {
  const card = h('article', { class: 'card tpl-card', 'data-template': t.id });
  const open = () => { location.hash = '#/templates/' + encodeURIComponent(t.id); };
  const nameBox = h('div', { class: 'tpl-name' });
  const zone = h('div', { class: 'tpl-zone' });

  function showName() {
    nameBox.replaceChildren(...[
      h('h2', {}, h('a', { href: '#/templates/' + encodeURIComponent(t.id), text: t.name })),
      t.isExpert ? h('span', { class: 'pill', text: 'HTML expert' }) : null,
      t.errors ? h('span', { class: 'pill none', text: t.errors + ' erreur(s)' }) : null].filter(Boolean));
  }

  function rename() {
    const input = h('input', { type: 'text', value: t.name, maxlength: '80', 'aria-label': 'Nouveau nom du modèle' });
    const submit = async () => {
      const name = input.value.trim();
      if (!name) { toast('Donnez un nom au modèle.', true); input.focus(); return; }
      const r = await api('PUT', '/api/templates/' + encodeURIComponent(t.id) + '/name', { name });
      if (!r.ok) { toast((r.data && r.data.message) || 'Renommage impossible.', true); return; }
      t.name = r.data.name;
      toast('Modèle renommé.');
      showName();
      await refreshStatus();
    };
    input.addEventListener('keydown', (e) => {
      if (e.key === 'Enter') { e.preventDefault(); submit(); }
      if (e.key === 'Escape') { e.preventDefault(); showName(); }
    });
    nameBox.replaceChildren(h('div', { class: 'row tpl-rename' }, input,
      h('button', { type: 'button', class: 'small primary', onclick: submit, text: 'Valider' }),
      h('button', { type: 'button', class: 'small', onclick: showName, text: 'Annuler' })));
    input.focus();
    input.select();
  }

  function askDelete() {
    const rules = t.rules || [];
    if (rules.length) {
      zone.replaceChildren(h('div', { class: 'warning-box', role: 'alert' },
        h('p', { text: 'Ce modèle est utilisé par ' + (rules.length === 1 ? 'la règle ' : 'les règles ') + rules.map((r) => '« ' + r.name + ' »').join(', ') + '. Choisissez un autre modèle dans ces règles avant de le supprimer.' }),
        h('div', { class: 'row' }, h('a', { class: 'button-link', href: '#/rules', text: 'Ouvrir les règles' }),
          h('button', { type: 'button', class: 'small', onclick: () => zone.replaceChildren(), text: 'Fermer' }))));
      return;
    }
    const cancel = h('button', { type: 'button', class: 'small', onclick: () => zone.replaceChildren(), text: 'Annuler' });
    zone.replaceChildren(h('div', { class: 'tpl-confirm', role: 'alert' },
      h('p', { text: 'Supprimer définitivement le modèle « ' + t.name + ' » ?' }),
      h('div', { class: 'row' },
        h('button', {
          type: 'button', class: 'small danger', text: 'Supprimer',
          onclick: async () => {
            const r = await api('DELETE', '/api/templates/' + encodeURIComponent(t.id));
            if (r.ok) { toast('Modèle supprimé.'); card.remove(); await refreshStatus(); } else { toast((r.data && r.data.message) || 'Suppression impossible.', true); }
          },
        }),
        cancel)));
    cancel.focus();
  }

  showName();
  card.append(
    thumbnail(t),
    h('div', { class: 'tpl-body' },
      nameBox,
      h('p', { class: 'muted small-text tpl-usage', text: usageText(t) }),
      h('div', { class: 'row tpl-actions' },
        h('button', { type: 'button', class: 'small primary', onclick: open, text: 'Modifier' }),
        h('button', { type: 'button', class: 'small', onclick: () => createTemplate(t.id, 'Copie de ' + t.name), text: 'Dupliquer' }),
        h('button', { type: 'button', class: 'small', onclick: rename, text: 'Renommer' }),
        h('button', { type: 'button', class: 'small danger', onclick: askDelete, text: 'Supprimer' })),
      zone));
  return card;
}

async function createTemplate(copyFrom, name) {
  const res = await api('POST', '/api/templates', { name: name.slice(0, 80), copyFrom });
  if (res.ok) {
    toast(copyFrom ? 'Copie créée : « ' + res.data.name + ' ».' : 'Modèle créé.');
    await refreshStatus();
    location.hash = '#/templates/' + encodeURIComponent(res.data.id);
  } else {
    toast((res.data && res.data.message) || 'Création impossible.', true);
  }
}

// ======================= éditeur =======================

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

// Résumé d'un bloc affiché dans son en-tête (bloc replié).
function summary(block) {
  const cut = (s) => { const t = String(s || '').replace(/\s+/g, ' ').trim(); return t.length > 48 ? t.slice(0, 47) + '…' : t; };
  switch (block.type) {
    case 'text': case 'disclaimer': return cut(block.text);
    case 'field': return cut((block.label || '') + ' ' + (block.value || ''));
    case 'image': case 'banner': return cut(block.altText) || (/^asset:/.test(block.source || '') ? 'image du PC' : '');
    case 'links': case 'social': return cut((block.items || []).map((i) => i.label).filter(Boolean).join(', '));
    case 'columns': return (block.columns || []).length + ' colonne(s)';
    case 'spacer': return (block.heightPx || 0) + ' px';
    default: return '';
  }
}

// Valeur d'un champ pour une personne de l'annuaire (comme le serveur : sans tenir compte de la casse du nom du champ).
function personValue(person, field) {
  if (!person) return '';
  if (field.toLowerCase() === 'email') return (person.email || '').trim();
  const fields = person.fields || {};
  const key = Object.keys(fields).find((k) => k.toLowerCase() === field.toLowerCase());
  return key ? String(fields[key] || '').trim() : '';
}

function conditionsHold(conditions, person) {
  return (conditions || []).every((c) => {
    const value = personValue(person, c.field || '');
    const expected = String(c.value || '').trim().toLowerCase();
    switch (c.operator) {
      case 'Empty': return value.length === 0;
      case 'EqualsValue': return value.toLowerCase() === expected;
      case 'NotEqualsValue': return value.toLowerCase() !== expected;
      default: return value.length > 0;
    }
  });
}

// Éditeur ouvert : enregistrement par Ctrl+S et alerte avant de quitter la page avec des changements non enregistrés.
let activeEditor = null;
window.addEventListener('beforeunload', (e) => {
  if (activeEditor && activeEditor.isActive() && activeEditor.dirty()) { e.preventDefault(); e.returnValue = ''; }
});
// Quitter l'éditeur par le menu : les modifications sont enregistrées automatiquement (comme un brouillon).
window.addEventListener('hashchange', () => {
  if (activeEditor && activeEditor.isActive() && activeEditor.dirty()) activeEditor.save(true);
});
document.addEventListener('keydown', (e) => {
  if ((e.ctrlKey || e.metaKey) && e.key.toLowerCase() === 's' && activeEditor && activeEditor.isActive()) {
    e.preventDefault();
    activeEditor.save();
  }
});

export async function renderTemplateEditor(main, id) {
  const res = await api('GET', '/api/templates/' + encodeURIComponent(id));
  if (!res.ok) {
    main.replaceChildren(h('p', { class: 'empty', text: 'Modèle introuvable.' }), h('p', {}, h('a', { href: '#/templates', text: '← Tous les modèles' })));
    return;
  }

  const template = res.data;
  template.style = template.style || {};
  template.blocks = template.blocks || [];
  const users = state.directory.filter((p) => p.kind === 'User' || p.kind === 'SharedMailbox');
  let previewPerson = users.length ? users[0].id : null;
  let previewMode = 'desktop';
  let lastPreview = null;
  let issuesByBlock = new Map();
  let dirty = false;
  const expanded = new WeakSet();
  let lastRemoved = null;
  let drag = null;

  const root = h('div', { class: 'tpl-editor' });
  const previewBox = h('div', { class: 'tpl-preview' });
  const issuesBox = h('div');
  const blocksBox = h('div', { class: 'block-list', 'data-depth': '0' });
  const undoBox = h('div');
  const live = h('div', { class: 'tpl-sr-only', 'aria-live': 'polite' });
  const dirtyBadge = h('span', { class: 'pill warning', text: 'Modifications non enregistrées', hidden: true });
  const titleText = h('span', { text: template.name });

  const announce = (message) => { live.textContent = ''; setTimeout(() => { live.textContent = message; }, 30); };
  const currentPerson = () => state.directory.find((p) => p.id === previewPerson) || null;

  // ---------- aperçu et vérifications ----------

  const refreshPreview = debounce(async () => {
    const r = await api('POST', '/api/preview', { template, personId: previewPerson });
    if (!r.data) return;
    lastPreview = r.data;
    const issues = [...(r.data.issues || []), ...(r.data.warnings || [])];
    issuesByBlock = groupIssues(issues);
    drawPreview();
    drawIssues(issues);
    markBlockIssues();
  }, 350);

  function drawPreview() {
    if (!lastPreview) return;
    if (!lastPreview.ok) {
      previewBox.replaceChildren(h('p', { class: 'warning-box', text: 'Aperçu indisponible tant que les erreurs (voir « Vérifications ») ne sont pas corrigées.' }));
      return;
    }
    if (previewMode === 'text') {
      previewBox.replaceChildren(h('pre', { class: 'preview-text', text: lastPreview.text }),
        h('p', { class: 'muted small-text', text: 'Version envoyée aux messageries qui n\'affichent pas la mise en forme.' }));
      return;
    }
    const frame = previewFrame(lastPreview.html);
    if (previewMode === 'phone') {
      previewBox.replaceChildren(h('div', { class: 'tpl-phone' }, frame),
        h('p', { class: 'muted small-text', text: 'Largeur d\'un téléphone (' + PHONE_WIDTH + ' px) : un élément plus large oblige le lecteur à faire défiler.' }));
    } else {
      previewBox.replaceChildren(frame);
    }
  }

  // « Bloc 3 › colonne 2 › Bloc 1 » → clé « 3/2/1 » (numérotation affichée dans l'éditeur).
  function issueKey(location) {
    const m = /^Bloc (\d+)(?: › colonne (\d+) › Bloc (\d+))?/.exec(location || '');
    if (!m) return null;
    return m[2] ? m[1] + '/' + m[2] + '/' + m[3] : m[1];
  }

  function groupIssues(issues) {
    const map = new Map();
    for (const i of issues) {
      const key = issueKey(i.location);
      if (!key) continue;
      if (!map.has(key)) map.set(key, []);
      map.get(key).push(i);
    }
    return map;
  }

  function blockAt(key) {
    const parts = key.split('/').map(Number);
    let block = template.blocks[parts[0] - 1];
    if (block && parts.length === 3) block = (((block.columns || [])[parts[1] - 1] || {}).blocks || [])[parts[2] - 1];
    return block;
  }

  // Emplacement lisible : « Bloc 3 (Texte) », « Bloc 2 (Colonnes) › colonne 1 › Bloc 1 (Image / logo) ».
  function friendlyLocation(location) {
    const key = issueKey(location);
    if (!key) return location;
    const parts = key.split('/');
    const top = template.blocks[Number(parts[0]) - 1];
    let text = 'Bloc ' + parts[0] + (top ? ' (' + blockLabel(top.type) + ')' : '');
    if (parts.length === 3) {
      const inner = blockAt(key);
      text += ' › colonne ' + parts[1] + ' › bloc ' + parts[2] + (inner ? ' (' + blockLabel(inner.type) + ')' : '');
    }
    return text;
  }

  function drawIssues(issues) {
    if (!issues.length) {
      issuesBox.replaceChildren(h('div', { class: 'ok-box', text: 'Aucun problème détecté : le modèle peut être publié.' }));
      return;
    }
    issuesBox.replaceChildren(h('ul', { class: 'issues' }, issues.map((i) => {
      const error = String(i.severity).toLowerCase() === 'error';
      const key = issueKey(i.location);
      return h('li', { class: error ? 'error' : 'warning' },
        (error ? 'Erreur' : 'Attention') + (i.location ? ' — ' + friendlyLocation(i.location) : '') + ' : ' + i.message,
        key ? h('button', { type: 'button', class: 'small tpl-goto', onclick: () => revealBlock(key), text: 'Voir le bloc' }) : null);
    })));
  }

  function revealBlock(key) {
    const block = blockAt(key);
    if (!block) return;
    expanded.add(block);
    const parts = key.split('/');
    if (parts.length === 3) expanded.add(template.blocks[Number(parts[0]) - 1]);
    drawBlocks();
    const card = blocksBox.querySelector('[data-key="' + key + '"]');
    if (card) {
      card.scrollIntoView({ block: 'center', behavior: 'smooth' });
      const target = card.querySelector('.block-body input, .block-body textarea, .block-body select, .block-body button') || card.querySelector('.block-toggle');
      if (target) target.focus({ preventScroll: true });
    }
  }

  function markBlockIssues() {
    for (const card of blocksBox.querySelectorAll('.block-card')) {
      const list = issuesByBlock.get(card.dataset.key) || [];
      const errors = list.filter((i) => String(i.severity).toLowerCase() === 'error').length;
      card.classList.toggle('has-error', errors > 0);
      card.classList.toggle('has-warning', errors === 0 && list.length > 0);
      const badge = card.querySelector(':scope > .block-head .block-issue');
      if (badge) {
        badge.hidden = list.length === 0;
        badge.textContent = errors ? errors + ' erreur(s)' : list.length + ' remarque(s)';
      }
      const box = card.querySelector(':scope > .block-body > .block-issues');
      if (box) {
        box.replaceChildren(...list.map((i) => h('p', { class: String(i.severity).toLowerCase() === 'error' ? 'block-issue-line error' : 'block-issue-line warning', text: i.message })));
      }
    }
    for (const box of blocksBox.querySelectorAll('.block-visibility')) box.dispatchEvent(new Event('refresh'));
  }

  // ---------- modification ----------

  function changed() {
    if (!dirty) { dirty = true; dirtyBadge.hidden = false; }
    refreshPreview();
  }

  function textInput(obj, key, { multiline = false, placeholder = '', label = '' } = {}) {
    const input = h(multiline ? 'textarea' : 'input', { type: multiline ? undefined : 'text', value: obj[key] ?? '', placeholder, 'aria-label': label || undefined });
    input.addEventListener('input', () => { obj[key] = input.value; changed(); });
    input.addEventListener('focus', () => { state.lastInput = { input, obj, key }; });
    return input;
  }

  function numberInput(obj, key, min, max, optional = false, label = '') {
    const input = h('input', { type: 'number', min, max, value: obj[key] ?? '', 'aria-label': label || undefined });
    input.addEventListener('input', () => {
      obj[key] = input.value === '' && optional ? null : Number(input.value);
      changed();
    });
    return input;
  }

  function colorInput(obj, key, fallback, label = '') {
    const input = h('input', { type: 'color', value: (obj[key] || fallback || '#333333').toLowerCase(), 'aria-label': label || undefined });
    input.addEventListener('input', () => { obj[key] = input.value.toUpperCase(); changed(); });
    return input;
  }

  function checkbox(obj, key, labelText) {
    const input = h('input', { type: 'checkbox', checked: Boolean(obj[key]) });
    input.addEventListener('change', () => { obj[key] = input.checked; changed(); });
    return h('label', { class: 'check' }, input, labelText);
  }

  function select(obj, key, options, label = '') {
    const el = h('select', { 'aria-label': label || undefined }, Object.entries(options).map(([value, text]) => h('option', { value, text })));
    el.value = obj[key] ?? Object.keys(options)[0];
    el.addEventListener('change', () => { obj[key] = el.value; changed(); });
    return el;
  }

  function field(labelText, control) {
    return h('div', {}, h('label', { text: labelText }), control);
  }

  // Image choisie sur le PC (référence « asset: ») ou adresse https d'une image déjà en ligne.
  function imageSource(block, { maxWidth = 200, maxHeight = 400, label = 'Image' } = {}) {
    const fromPc = /^asset:/.test(block.source || '');
    const picker = imagePicker((img) => {
      block.source = img.source;
      Object.assign(block, fitImage(img.width, img.height, maxWidth, maxHeight));
      drawBlocks();
      changed();
    }, fromPc ? 'Changer d\'image…' : 'Choisir une image sur le PC…');
    const row = fromPc
      ? h('div', { class: 'row' }, h('img', { class: 'thumb', src: '/api/assets/' + block.source.slice('asset:'.length), alt: '' }),
        h('span', { class: 'muted', text: 'Image choisie sur le PC (PNG, JPG ou GIF).' }), picker,
        h('button', { type: 'button', class: 'small', onclick: () => { block.source = 'https://'; drawBlocks(); changed(); }, text: 'Utiliser une adresse https' }))
      : h('div', { class: 'stack' }, h('div', { class: 'row' }, picker, h('span', { class: 'muted', text: 'ou indiquez l\'adresse d\'une image déjà en ligne :' })),
        textInput(block, 'source', { placeholder: 'https://www.votre-site.fr/image.png', label: 'Adresse de l\'image' }));
    return field(label, row);
  }

  function blockEditor(block) {
    switch (block.type) {
      case 'text': {
        const custom = { on: Boolean(block.color) };
        const colorBox = h('div', { class: 'row' });
        const toggle = h('input', { type: 'checkbox', checked: custom.on });
        const drawColor = () => colorBox.replaceChildren(h('label', { class: 'check' }, toggle, 'Couleur personnalisée'), custom.on ? colorInput(block, 'color', template.style.textColor, 'Couleur du texte') : '');
        toggle.addEventListener('change', () => { custom.on = toggle.checked; block.color = custom.on ? (template.style.textColor || '#333333') : null; drawColor(); changed(); });
        drawColor();
        return [field('Texte', textInput(block, 'text', { multiline: true })),
          h('div', { class: 'row' }, checkbox(block, 'bold', 'Gras'), checkbox(block, 'italic', 'Italique'), checkbox(block, 'useAccentColor', 'Couleur d\'accent')),
          h('div', { class: 'grid-fields' }, field('Taille (px, facultatif)', numberInput(block, 'fontSizePx', 8, 32, true)), colorBox)];
      }
      case 'field':
        return [h('div', { class: 'grid-fields' }, field('Libellé', textInput(block, 'label')), field('Valeur', textInput(block, 'value')), field('Lien', select(block, 'link', LINK_KINDS))),
          h('p', { class: 'muted small-text', text: 'La ligne disparaît automatiquement si la valeur est vide pour une personne.' })];
      case 'image':
        return [imageSource(block),
          field('Texte alternatif (obligatoire)', textInput(block, 'altText')),
          h('div', { class: 'grid-fields' }, field('Largeur (px)', numberInput(block, 'widthPx', 1, 600)), field('Hauteur (px)', numberInput(block, 'heightPx', 1, 400)), field('Lien (facultatif)', textInput(block, 'linkUrl', { placeholder: 'https://' })))];
      case 'banner':
        return [imageSource(block, { maxWidth: 600, maxHeight: 300, label: 'Image de la bannière' }),
          field('Texte de la bannière (obligatoire)', textInput(block, 'altText', { placeholder: 'Ex. : Retrouvez-nous au salon, stand B12' })),
          field('Adresse ouverte au clic (obligatoire)', textInput(block, 'linkUrl', { placeholder: 'https://www.votre-site.fr/evenement' })),
          h('div', { class: 'grid-fields' }, field('Largeur (px, 600 au plus)', numberInput(block, 'widthPx', 50, 600)), field('Hauteur (px)', numberInput(block, 'heightPx', 10, 300))),
          h('p', { class: 'muted small-text', text: 'Le texte de la bannière s\'affiche si l\'image est bloquée et figure dans la version texte. Astuce : utilisez une période dans une règle pour une campagne temporaire.' })];
      case 'separator':
        return [h('div', { class: 'grid-fields' }, field('Épaisseur (px)', numberInput(block, 'thicknessPx', 1, 4)), field('Couleur', colorInput(block, 'color', template.style.accentColor)))];
      case 'spacer':
        return [field('Hauteur (px)', numberInput(block, 'heightPx', 1, 40))];
      case 'links':
        return [linkItems(block, false)];
      case 'social':
        return [linkItems(block, true),
          field('Taille des icônes (px)', numberInput(block, 'iconSizePx', 12, 48)),
          h('p', { class: 'muted small-text', text: 'Sans icône, le réseau s\'affiche en lien texte. Les icônes sont facultatives : utilisez seulement des images que vous avez le droit d\'utiliser (par exemple le logo officiel fourni par le réseau).' })];
      case 'disclaimer':
        return [field('Texte', textInput(block, 'text', { multiline: true })),
          h('div', { class: 'grid-fields' }, field('Taille (px)', numberInput(block, 'fontSizePx', 8, 14)), field('Couleur', colorInput(block, 'color', '#777777')))];
      case 'columns':
        return [columnsEditor(block)];
      default:
        return [h('p', { class: 'muted', text: 'Ce type de bloc n\'est pas modifiable dans la console (il est conservé tel quel).' })];
    }
  }

  // Liste de liens (bloc « Liens ») ou de réseaux sociaux (avec réseau prédéfini et icône facultative).
  function linkItems(block, social) {
    const box = h('div', { class: 'stack' });
    block.items = block.items || [];
    const draw = () => {
      box.replaceChildren(...block.items.map((item, i) => {
        const placeholder = social ? ((NETWORKS.find(([n]) => n === item.label) || NETWORKS[NETWORKS.length - 1])[1]) : 'https://';
        const label = textInput(item, 'label', { placeholder: social ? 'Ex. : LinkedIn' : 'Libellé', label: 'Libellé du lien ' + (i + 1) });
        const url = textInput(item, 'url', { placeholder, label: 'Adresse du lien ' + (i + 1) });
        const row = h('div', { class: 'tpl-link-row' });
        if (social) {
          const preset = h('select', { 'aria-label': 'Réseau ' + (i + 1) }, NETWORKS.map(([n]) => h('option', { value: n, text: n })));
          preset.value = NETWORKS.some(([n]) => n === item.label) ? item.label : 'Autre';
          preset.addEventListener('change', () => {
            if (preset.value !== 'Autre') { item.label = preset.value; }
            draw();
            changed();
          });
          row.append(preset);
        }
        row.append(label, url,
          h('button', { type: 'button', class: 'small danger', 'aria-label': (social ? 'Retirer le réseau ' : 'Retirer le lien ') + (i + 1), title: 'Retirer', onclick: () => { block.items.splice(i, 1); draw(); changed(); }, text: '✕' }));
        if (!social) return row;
        const icon = item.iconSource
          ? h('div', { class: 'row' },
            h('img', { class: 'thumb tpl-icon', src: /^asset:/.test(item.iconSource) ? '/api/assets/' + item.iconSource.slice('asset:'.length) : item.iconSource, alt: '' }),
            h('button', { type: 'button', class: 'small', onclick: () => { item.iconSource = null; draw(); changed(); }, text: 'Retirer l\'icône' }))
          : imagePicker((img) => { item.iconSource = img.source; draw(); changed(); }, 'Ajouter une icône (facultatif)…');
        return h('div', { class: 'tpl-social-item' }, row, icon);
      }),
      block.items.length < 12
        ? h('button', { type: 'button', class: 'small', onclick: () => { block.items.push(social ? { label: '', url: '', iconSource: null } : { label: '', url: 'https://' }); draw(); changed(); }, text: social ? '+ Ajouter un réseau' : '+ Ajouter un lien' })
        : h('p', { class: 'muted small-text', text: '12 au plus.' }));
    };
    draw();
    return box;
  }

  function columnsEditor(block) {
    block.columns = block.columns || [];
    const wrap = h('div', { class: 'stack' });
    const grid = h('div', { class: 'tpl-columns' });
    block.columns.forEach((column, c) => {
      column.blocks = column.blocks || [];
      const list = h('div', { class: 'block-list', 'data-depth': '1' });
      drawList(list, column.blocks, { parent: block, column: c });
      const remove = block.columns.length > 1
        ? h('button', {
          type: 'button', class: 'small danger', title: 'Ses blocs sont déplacés dans la colonne voisine',
          onclick: () => {
            const [gone] = block.columns.splice(c, 1);
            const target = block.columns[Math.max(0, c - 1)];
            target.blocks.push(...gone.blocks);
            drawBlocks(); changed();
            announce('Colonne retirée ; ses blocs sont dans la colonne ' + Math.max(1, c) + '.');
          },
          text: 'Retirer la colonne',
        })
        : null;
      grid.append(h('section', { class: 'tpl-column', 'aria-label': 'Colonne ' + (c + 1) },
        h('div', { class: 'tpl-column-head' }, h('strong', { text: 'Colonne ' + (c + 1) }), remove),
        h('div', { class: 'grid-fields' },
          field('Largeur (px)', numberInput(column, 'widthPx', 20, 600, true, 'Largeur de la colonne ' + (c + 1) + ' (vide : automatique)')),
          field('Alignement', select(column, 'verticalAlign', ALIGNS, 'Alignement vertical de la colonne ' + (c + 1))),
          c < block.columns.length - 1 ? field('Espace à droite (px)', numberInput(column, 'paddingRightPx', 0, 40, false, 'Espace après la colonne ' + (c + 1))) : null),
        list,
        addSelect((type) => { const b = newBlock(type); column.blocks.push(b); expanded.add(b); drawBlocks(); changed(); }, true)));
    });
    wrap.append(grid,
      h('div', { class: 'row' },
        block.columns.length < 3
          ? h('button', { type: 'button', class: 'small', onclick: () => { block.columns.push({ widthPx: null, verticalAlign: 'Top', paddingRightPx: 12, blocks: [] }); drawBlocks(); changed(); }, text: '+ Ajouter une colonne' })
          : null,
        h('span', { class: 'muted small-text', text: 'Largeur vide : automatique. Glissez les blocs d\'une colonne à l\'autre, ou utilisez les flèches ← → sur la poignée ⠿.' })));
    return wrap;
  }

  // Liste déroulante d'ajout (dans une colonne : pas de colonnes imbriquées).
  function addSelect(onAdd, inColumn) {
    const el = h('select', { class: 'tpl-add-select', 'aria-label': inColumn ? 'Ajouter un bloc dans cette colonne' : 'Ajouter un bloc' },
      h('option', { value: '', text: inColumn ? '+ Ajouter dans cette colonne…' : '+ Ajouter un bloc…' }),
      Object.entries(BLOCKS).filter(([t]) => !(inColumn && t === 'columns')).map(([value, info]) => h('option', { value, text: info.label })));
    el.addEventListener('change', () => { if (el.value) onAdd(el.value); el.value = ''; });
    return el;
  }

  // Affichage conditionnel : « Afficher seulement si le champ … est rempli / vaut … ».
  function visibilityEditor(block) {
    block.conditions = block.conditions || [];
    const box = h('div', { class: 'block-visibility' });
    const fieldOptions = (current) => {
      const list = [...FIELDS];
      if (current && !list.some(([k]) => k === current)) list.push([current, current]);
      return list;
    };
    const draw = () => {
      const mode = h('select', { 'aria-label': 'Quand afficher ce bloc' },
        h('option', { value: 'always', text: 'Toujours afficher ce bloc' }),
        h('option', { value: 'if', text: 'Afficher seulement si…' }));
      mode.value = block.conditions.length ? 'if' : 'always';
      mode.addEventListener('change', () => {
        block.conditions.length = 0;
        if (mode.value === 'if') block.conditions.push({ field: 'department', operator: 'EqualsValue', value: '' });
        draw(); changed();
      });
      const rows = block.conditions.map((c, i) => {
        const fieldSel = h('select', { 'aria-label': 'Champ de la condition ' + (i + 1) }, fieldOptions(c.field).map(([k, l]) => h('option', { value: k, text: l })));
        fieldSel.value = c.field;
        fieldSel.addEventListener('change', () => { c.field = fieldSel.value; changed(); refresh(); });
        const op = h('select', { 'aria-label': 'Comparaison de la condition ' + (i + 1) }, Object.entries(OPERATORS).map(([k, l]) => h('option', { value: k, text: l })));
        op.value = c.operator || 'NotEmpty';
        op.addEventListener('change', () => { c.operator = op.value; if (!/Value$/.test(c.operator)) c.value = null; draw(); changed(); });
        const needsValue = /Value$/.test(op.value);
        const value = h('input', { type: 'text', value: c.value || '', placeholder: 'Ex. : Ventes', maxlength: '200', 'aria-label': 'Valeur de la condition ' + (i + 1) });
        value.addEventListener('input', () => { c.value = value.value; changed(); refresh(); });
        return h('div', { class: 'tpl-condition' },
          h('span', { class: 'muted', text: i === 0 ? 'si' : 'et si' }), fieldSel, op, needsValue ? value : null,
          h('button', { type: 'button', class: 'small danger', 'aria-label': 'Retirer la condition ' + (i + 1), onclick: () => { block.conditions.splice(i, 1); draw(); changed(); }, text: '✕' }));
      });
      const hint = h('p', { class: 'small-text tpl-visibility-hint' });
      const refresh = () => {
        const person = currentPerson();
        if (!block.conditions.length || !person) { hint.hidden = true; return; }
        hint.hidden = false;
        const shown = conditionsHold(block.conditions, person);
        hint.className = 'small-text tpl-visibility-hint ' + (shown ? 'shown' : 'hidden-for');
        hint.textContent = (shown ? 'Affiché pour ' : 'Masqué pour ') + personName(person) + ' (personne de l\'aperçu).';
      };
      box.onrefresh = refresh;
      refresh();
      box.replaceChildren(...[h('div', { class: 'row' }, h('span', { class: 'tpl-visibility-label', text: 'Affichage :' }), mode),
        ...rows,
        block.conditions.length && block.conditions.length < 5
          ? h('button', { type: 'button', class: 'small', onclick: () => { block.conditions.push({ field: 'jobTitle', operator: 'NotEmpty', value: null }); draw(); changed(); }, text: '+ Ajouter une condition (toutes doivent être vraies)' })
          : null,
        hint].filter(Boolean));
    };
    box.addEventListener('refresh', () => box.onrefresh && box.onrefresh());
    draw();
    return box;
  }

  // ---------- liste de blocs : glisser-déposer, clavier, dupliquer, supprimer ----------

  function keyFor(ctx, index) {
    return ctx ? (template.blocks.indexOf(ctx.parent) + 1) + '/' + (ctx.column + 1) + '/' + (index + 1) : String(index + 1);
  }

  function moveBlock(fromList, fromIndex, toList, toIndex) {
    const [block] = fromList.splice(fromIndex, 1);
    if (fromList === toList && toIndex > fromIndex) toIndex -= 1;
    toList.splice(Math.max(0, Math.min(toIndex, toList.length)), 0, block);
    return block;
  }

  function drawList(container, list, ctx) {
    container.replaceChildren();
    container.ondragover = (e) => {
      if (!drag || list.length) return;
      if (ctx && drag.block.type === 'columns') return;
      e.preventDefault();
      e.stopPropagation();
      container.classList.add('drop-into');
    };
    container.ondragleave = () => container.classList.remove('drop-into');
    container.ondrop = (e) => {
      container.classList.remove('drop-into');
      if (!drag || list.length) return;
      if (ctx && drag.block.type === 'columns') return;
      e.preventDefault();
      e.stopPropagation();
      moveBlock(drag.list, drag.index, list, 0);
      drag = null;
      drawBlocks(); changed();
    };
    if (!list.length) {
      container.append(h('p', { class: 'muted small-text tpl-empty-list', text: ctx ? 'Colonne vide : ajoutez un bloc ou glissez-en un ici.' : 'Aucun bloc : ajoutez-en un ci-dessous.' }));
      return;
    }
    list.forEach((block, index) => container.append(blockCard(block, index, list, ctx)));
  }

  function blockCard(block, index, list, ctx) {
    const key = keyFor(ctx, index);
    const isOpen = expanded.has(block);
    const card = h('div', { class: 'block-card' + (isOpen ? ' open' : ''), 'data-key': key, 'data-type': block.type });
    const position = (ctx ? 'Colonne ' + (ctx.column + 1) + ', bloc ' : 'Bloc ') + (index + 1);
    const body = h('div', { class: 'block-body', hidden: !isOpen });

    const focusHandle = (b) => {
      const target = [...blocksBox.querySelectorAll('.block-card')].find((el) => el.blockRef === b);
      if (target) target.querySelector('.block-handle').focus();
    };
    const step = (delta) => {
      const to = index + delta;
      if (to < 0 || to >= list.length) return;
      moveBlock(list, index, list, delta > 0 ? to + 1 : to);
      drawBlocks(); changed();
      focusHandle(block);
      announce(blockLabel(block.type) + ' déplacé en position ' + (to + 1) + ' sur ' + list.length + '.');
    };
    const toColumn = (delta) => {
      if (!ctx) return;
      const target = ctx.parent.columns[ctx.column + delta];
      if (!target) return;
      moveBlock(list, index, target.blocks, target.blocks.length);
      drawBlocks(); changed();
      focusHandle(block);
      announce(blockLabel(block.type) + ' déplacé dans la colonne ' + (ctx.column + delta + 1) + '.');
    };

    // Poignée : glissable à la souris, flèches au clavier. Seule la poignée est « glissable » :
    // la sélection de texte dans les champs du bloc reste possible.
    const handle = h('span', {
      class: 'block-handle', role: 'button', tabindex: '0', draggable: 'true', 'aria-roledescription': 'poignée de déplacement',
      'aria-label': 'Déplacer : ' + position + ' (' + blockLabel(block.type) + '). Flèches haut et bas pour changer de place' + (ctx ? ', gauche et droite pour changer de colonne.' : '.'),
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
      e.dataTransfer.setData('text/plain', blockLabel(block.type));
      if (e.dataTransfer.setDragImage) e.dataTransfer.setDragImage(card, 16, 16);
      card.classList.add('dragging');
    });
    handle.addEventListener('dragend', () => {
      card.classList.remove('dragging');
      drag = null;
      for (const el of blocksBox.querySelectorAll('.drop-before, .drop-after, .drop-into')) el.classList.remove('drop-before', 'drop-after', 'drop-into');
    });
    // Empêche de glisser les images de l'éditeur (vignettes) comme si c'était un bloc.
    card.addEventListener('dragstart', (e) => { if (e.target !== handle) e.stopPropagation(); });
    card.addEventListener('dragover', (e) => {
      if (!drag || drag.block === block) return;
      if (ctx && drag.block.type === 'columns') return;
      if (drag.block.type === 'columns' && drag.block.columns && drag.block.columns.some((c) => c.blocks === list)) return;
      e.preventDefault();
      e.stopPropagation();
      const rect = card.getBoundingClientRect();
      const after = e.clientY > rect.top + rect.height / 2;
      card.classList.toggle('drop-after', after);
      card.classList.toggle('drop-before', !after);
    });
    card.addEventListener('dragleave', () => card.classList.remove('drop-before', 'drop-after'));
    card.addEventListener('drop', (e) => {
      if (!drag || drag.block === block) return;
      if (ctx && drag.block.type === 'columns') return;
      e.preventDefault();
      e.stopPropagation();
      const after = card.classList.contains('drop-after');
      card.classList.remove('drop-before', 'drop-after');
      const moved = moveBlock(drag.list, drag.index, list, index + (after ? 1 : 0));
      drag = null;
      drawBlocks(); changed();
      announce(blockLabel(moved.type) + ' déplacé.');
    });

    const conditional = block.conditions && block.conditions.length > 0;
    const toggle = h('button', { type: 'button', class: 'block-toggle', 'aria-expanded': String(isOpen) },
      h('span', { class: 'block-type', text: (index + 1) + '. ' + blockLabel(block.type) }),
      h('span', { class: 'block-summary muted', text: summary(block) }),
      conditional ? h('span', { class: 'pill', text: 'Conditionnel' }) : null,
      h('span', { class: 'pill none block-issue', hidden: true }));
    toggle.addEventListener('click', () => {
      const open = body.hidden;
      body.hidden = !open;
      card.classList.toggle('open', open);
      toggle.setAttribute('aria-expanded', String(open));
      if (open) expanded.add(block); else expanded.delete(block);
    });

    const actions = h('div', { class: 'row block-actions' },
      h('button', { type: 'button', class: 'small', 'aria-label': 'Monter : ' + position, title: 'Monter', disabled: index === 0, onclick: () => step(-1), text: '↑' }),
      h('button', { type: 'button', class: 'small', 'aria-label': 'Descendre : ' + position, title: 'Descendre', disabled: index === list.length - 1, onclick: () => step(1), text: '↓' }),
      h('button', {
        type: 'button', class: 'small', 'aria-label': 'Dupliquer : ' + position, title: 'Dupliquer',
        onclick: () => {
          const copy = clone(block);
          list.splice(index + 1, 0, copy);
          expanded.add(copy);
          drawBlocks(); changed();
          focusHandle(copy);
          announce(blockLabel(block.type) + ' dupliqué.');
        },
        text: '⧉',
      }),
      h('button', {
        type: 'button', class: 'small danger', 'aria-label': 'Supprimer : ' + position, title: 'Supprimer',
        onclick: () => {
          list.splice(index, 1);
          lastRemoved = { block, list, index };
          drawBlocks(); changed();
          showUndo();
        },
        text: '✕',
      }));

    body.append(...blockEditor(block), visibilityEditor(block), h('div', { class: 'block-issues' }));
    card.append(h('div', { class: 'block-head' }, handle, toggle, actions), body);
    card.blockRef = block;
    return card;
  }

  function showUndo() {
    if (!lastRemoved) { undoBox.replaceChildren(); return; }
    const undo = h('button', {
      type: 'button', class: 'small',
      onclick: () => {
        const { block, list, index } = lastRemoved;
        list.splice(Math.min(index, list.length), 0, block);
        lastRemoved = null;
        showUndo(); drawBlocks(); changed();
        announce('Bloc rétabli.');
      },
      text: 'Annuler la suppression',
    });
    undoBox.replaceChildren(h('div', { class: 'tpl-undo', role: 'status' }, h('span', { text: blockLabel(lastRemoved.block.type) + ' supprimé.' }), undo));
  }

  function drawBlocks() {
    const scroll = window.scrollY;
    drawList(blocksBox, template.blocks, null);
    markBlockIssues();
    window.scrollTo(0, scroll);
  }

  // Palette d'ajout (blocs de premier niveau).
  const palette = h('div', { class: 'tpl-palette', role: 'group', 'aria-label': 'Ajouter un bloc' },
    Object.entries(BLOCKS).map(([type, info]) => h('button', {
      type: 'button', class: 'tpl-palette-item', 'data-add': type, title: info.help,
      onclick: () => {
        const block = newBlock(type);
        template.blocks.push(block);
        expanded.add(block);
        for (const c of block.columns || []) for (const inner of c.blocks) expanded.add(inner);
        lastRemoved = null; showUndo();
        drawBlocks(); changed();
        const cards = blocksBox.querySelectorAll(':scope > .block-card');
        const last = cards[cards.length - 1];
        if (last) { last.scrollIntoView({ block: 'nearest' }); last.querySelector('.block-handle').focus({ preventScroll: true }); }
        announce(info.label + ' ajouté en fin de signature.');
      },
    }, h('span', { class: 'tpl-palette-icon', 'aria-hidden': 'true', text: info.icon }), h('span', { text: info.label }))));

  const chips = h('div', { class: 'chips' }, FIELDS.map(([key, label]) => h('button', {
    type: 'button', class: 'chip', title: 'Insérer {{' + key + '}}', text: label,
    onclick: () => {
      const target = state.lastInput;
      if (!target || !document.body.contains(target.input)) { toast('Cliquez d\'abord dans un champ de texte.'); return; }
      const token = '{{' + key + '}}';
      const { input } = target;
      const start = input.selectionStart ?? input.value.length;
      input.value = input.value.slice(0, start) + token + input.value.slice(input.selectionEnd ?? start);
      target.obj[target.key] = input.value;
      input.focus();
      changed();
    },
  })));

  // ---------- en-tête, style, aperçu ----------

  const personSelect = h('select', { id: 'tpl-preview-person', 'aria-label': 'Personne de l\'aperçu' }, users.map((p) => h('option', { value: p.id, text: personName(p) })));
  if (previewPerson) personSelect.value = previewPerson;
  personSelect.addEventListener('change', () => {
    previewPerson = personSelect.value;
    refreshPreview();
    for (const box of blocksBox.querySelectorAll('.block-visibility')) box.dispatchEvent(new Event('refresh'));
  });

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

  const nameInput = h('input', { type: 'text', id: 'tpl-name', value: template.name, maxlength: '80' });
  nameInput.addEventListener('input', () => { template.name = nameInput.value; titleText.textContent = nameInput.value || 'Sans nom'; changed(); });
  const fontSelect = h('select', {}, FONTS.map((f) => h('option', { value: f, text: f.split(',')[0] })));
  if (template.style.fontFamily && !FONTS.includes(template.style.fontFamily)) fontSelect.append(h('option', { value: template.style.fontFamily, text: template.style.fontFamily.split(',')[0] }));
  fontSelect.value = template.style.fontFamily || FONTS[0];
  fontSelect.addEventListener('change', () => { template.style.fontFamily = fontSelect.value; changed(); });

  let saving = false;
  async function save(leaving = false) {
    if (saving) return;
    if (!template.name || !template.name.trim()) {
      if (leaving) template.name = 'Modèle sans nom';
      else { toast('Donnez un nom au modèle avant d\'enregistrer.', true); nameInput.focus(); return; }
    }
    saving = true;
    try {
      const r = await api('PUT', '/api/templates/' + encodeURIComponent(template.id), template);
      if (!r.ok) { toast((r.data && r.data.message) || 'Enregistrement impossible.', true); return; }
      dirty = false;
      dirtyBadge.hidden = true;
      const errors = (r.data.issues || []).filter((i) => i.severity === 'Error');
      const what = leaving ? 'Modifications du modèle « ' + template.name + ' » enregistrées automatiquement' : 'Modèle enregistré';
      toast(errors.length ? what + ', mais ' + errors.length + ' erreur(s) empêcheront la publication.' : what + '.', errors.length > 0);
      await refreshStatus();
    } finally {
      saving = false;
    }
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
  const simpleButton = h('button', { type: 'button', class: 'tab', role: 'tab', onclick: () => setMode(false), text: 'Éditeur simple (blocs)' });
  const expertButton = h('button', { type: 'button', class: 'tab', role: 'tab', onclick: () => setMode(true), text: 'Expert (HTML)' });
  const modeBar = h('div', { class: 'tabs', role: 'tablist', 'aria-label': 'Mode d\'édition' }, simpleButton, expertButton);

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

  const simpleCards = [];
  function applyMode(expert) {
    for (const el of simpleCards) el.hidden = expert;
    styleGrid.hidden = expert;
    expertPane.hidden = !expert;
    simpleButton.setAttribute('aria-selected', String(!expert));
    expertButton.setAttribute('aria-selected', String(expert));
  }

  function setMode(expert) {
    applyMode(expert);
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

  const fieldsCard = h('div', { class: 'card stack' },
    h('h3', { text: 'Informations de la personne' }),
    h('p', { class: 'muted small-text', text: 'Cliquez dans un champ de texte, puis sur une information pour l\'insérer. Ajoutez « |texte » pour une valeur de repli, par exemple {{jobTitle|Collaborateur}}.' }),
    chips);
  const blocksCard = h('div', { class: 'card stack' },
    h('div', { class: 'row', style: 'justify-content:space-between' },
      h('h2', { text: 'Contenu de la signature' }),
      h('div', { class: 'row' },
        h('button', { type: 'button', class: 'small', onclick: () => { forEachBlock((b) => expanded.add(b)); drawBlocks(); }, text: 'Tout déplier' }),
        h('button', { type: 'button', class: 'small', onclick: () => { forEachBlock((b) => expanded.delete(b)); drawBlocks(); }, text: 'Tout replier' }))),
    h('p', { class: 'muted small-text', text: 'Cliquez sur un bloc pour le modifier. Pour changer l\'ordre : glissez la poignée ⠿, ou placez-vous dessus et utilisez les flèches du clavier.' }),
    blocksBox,
    undoBox,
    h('div', {}, h('h3', { text: 'Ajouter un bloc' }), palette));
  simpleCards.push(fieldsCard, blocksCard);

  function forEachBlock(fn) {
    for (const b of template.blocks) {
      fn(b);
      if (b.type === 'columns') for (const c of b.columns || []) for (const inner of c.blocks || []) fn(inner);
    }
  }

  // Modèle court : tout est déplié ; modèle long : blocs repliés (résumé visible).
  const totalBlocks = (() => { let n = 0; forEachBlock(() => { n += 1; }); return n; })();
  if (totalBlocks <= 4) forEachBlock((b) => expanded.add(b));

  drawBlocks();
  root.append(
    h('div', { class: 'page-head' },
      h('div', {}, h('a', { href: '#/templates', text: '← Tous les modèles' }), h('h1', {}, 'Modifier le modèle « ', titleText, ' »')),
      h('div', { class: 'row' }, dirtyBadge,
        h('button', { type: 'button', class: 'primary', onclick: () => save(), title: 'Enregistrer (Ctrl+S)', text: 'Enregistrer' }))),
    h('div', { class: 'grid-2 tpl-layout' },
      h('div', { class: 'stack' },
        modeBar,
        h('div', { class: 'card stack' },
          h('div', {}, h('label', { for: 'tpl-name', text: 'Nom du modèle' }), nameInput),
          styleGrid),
        fieldsCard,
        blocksCard,
        expertPane),
      h('div', { class: 'stack tpl-side' },
        h('div', { class: 'card stack' },
          h('div', { class: 'row', style: 'justify-content:space-between' }, h('h2', { text: 'Aperçu' }),
            h('div', { class: 'row' }, h('label', { for: 'tpl-preview-person', class: 'tpl-inline-label', text: 'Pour :' }), personSelect)),
          previewModes,
          previewBox,
          h('p', { class: 'muted small-text', text: 'Ce que vous voyez est la signature exacte qui sera envoyée (le texte « Bonjour… » sert seulement à la situer dans un message).' })),
        h('div', { class: 'card' }, h('h3', { text: 'Vérifications' }), issuesBox))),
    live);
  main.replaceChildren(root);

  const expertAtStart = Boolean(template.customHtml && template.customHtml.trim());
  applyMode(expertAtStart);
  activeEditor = { isActive: () => document.body.contains(root), dirty: () => dirty, save };
  refreshPreview();
}
