// Chantier R1 « Signatures et bannières » : réglages rapides de l'éditeur. Les choix les plus courants (logo, coordonnées
// affichées, couleurs, bannière, images à retirer d'une signature personnelle) sans parcourir la liste des éléments :
// chaque réglage modifie les blocs de la signature, comme la liste détaillée, et passe par l'historique (Annuler /
// Rétablir). Aucune donnée insérée par innerHTML.
import { h, imagePicker, fitImage, helpTip } from './core.js';

// Coordonnées proposées : information de la personne et ligne « libellé : valeur » ajoutée (masquée si vide).
const CONTACTS = [
  { key: 'telephone', label: 'Téléphone', block: () => ({ type: 'field', label: 'Tél. :', value: '{{telephone}}', link: 'Phone' }) },
  { key: 'internalPhone', label: 'Téléphone interne', block: () => ({ type: 'field', label: 'Tél. interne :', value: '{{internalPhone}}', link: 'Phone' }) },
  { key: 'mobile', label: 'Mobile', block: () => ({ type: 'field', label: 'Mobile :', value: '{{mobile}}', link: 'Phone' }) },
  { key: 'email', label: 'E-mail', block: () => ({ type: 'field', label: 'E-mail :', value: '{{email}}', link: 'Email' }) },
  { key: 'street', label: 'Adresse', block: () => ({ type: 'field', label: 'Adresse :', value: '{{street}}, {{postalCode}} {{city}}', link: 'None' }) },
  { key: 'website', label: 'Site web', block: () => ({ type: 'field', label: 'Site :', value: '{{website}}', link: 'Url' }) },
];

// Couleurs prêtes à l'emploi (accent et liens ; texte foncé lisible).
const PALETTES = [
  { id: 'bleu', label: 'Bleu', style: { textColor: '#333333', accentColor: '#0B5394', linkColor: '#0B5394' } },
  { id: 'vert', label: 'Vert', style: { textColor: '#333333', accentColor: '#1E7B4A', linkColor: '#1E7B4A' } },
  { id: 'bordeaux', label: 'Bordeaux', style: { textColor: '#333333', accentColor: '#8C1C3A', linkColor: '#8C1C3A' } },
  { id: 'orange', label: 'Orange', style: { textColor: '#333333', accentColor: '#B5530F', linkColor: '#A04A0D' } },
  { id: 'anthracite', label: 'Gris anthracite', style: { textColor: '#2B2B2B', accentColor: '#3A4250', linkColor: '#2F5D8A' } },
];
const DEFAULT_STYLE = { textColor: '#333333', accentColor: '#0B5394', linkColor: '#0B5394' };

const tokenOf = (block) => String(block.type === 'field' ? block.value : block.type === 'text' ? block.text : '');
const uses = (block, key) => new RegExp('\\{\\{\\s*' + key + '\\b').test(tokenOf(block));
const imageUrl = (source) => (/^asset:/.test(source || '') ? '/api/assets/' + String(source).slice('asset:'.length) : /^https:\/\/./.test(source || '') ? source : null);

// Tous les blocs (colonnes comprises), avec la liste qui les contient.
function walk(template) {
  const out = [];
  (template.blocks || []).forEach((block, index) => {
    out.push({ block, list: template.blocks, index });
    if (block.type === 'columns') (block.columns || []).forEach((c) => (c.blocks || []).forEach((inner, j) => out.push({ block: inner, list: c.blocks, index: j })));
  });
  return out;
}

const remove = (entry) => { const i = entry.list.indexOf(entry.block); if (i >= 0) entry.list.splice(i, 1); };

// ---------- logo : où il se trouve, et le déplacer ----------

const POSITIONS = [
  { id: 'gauche', label: 'À gauche', say: 'à gauche du texte' },
  { id: 'dessus', label: 'Au-dessus', say: 'au-dessus du texte' },
  { id: 'droite', label: 'À droite', say: 'à droite du texte' },
  { id: 'dessous', label: 'En dessous', say: 'sous le texte' },
];
// Tailles proposées (largeur et hauteur au plus, proportions conservées).
const SIZES = [
  { id: 'petit', label: 'Petit', width: 90, height: 50 },
  { id: 'moyen', label: 'Moyen', width: 140, height: 70 },
  { id: 'grand', label: 'Grand', width: 200, height: 90 },
];
// Éléments qui restent en bas, sur toute la largeur, quelle que soit la place du logo (la suite de ces éléments en fin
// de signature : trait, liens, réseaux, bannière, mentions légales).
const FOOTER = ['banner', 'disclaimer', 'separator', 'links', 'social', 'spacer'];

// Le logo : l'image dont le texte alternatif dit « logo », sinon la première image (hors bannière).
export function logoEntry(template) {
  const all = walk(template);
  return all.find((e) => e.block.type === 'image' && /logo/i.test(e.block.altText || '')) || all.find((e) => e.block.type === 'image') || null;
}

// Place actuelle : colonne de gauche ou de droite à côté du texte, sinon au-dessus ou en dessous du texte.
export function logoPosition(template) {
  const entry = logoEntry(template);
  if (!entry) return null;
  const blocks = template.blocks || [];
  for (const b of blocks) {
    if (b.type !== 'columns' || !(b.columns || []).length) continue;
    const at = b.columns.findIndex((c) => (c.blocks || []).includes(entry.block));
    if (at === 0 && b.columns.length > 1) return 'gauche';
    if (at === b.columns.length - 1 && at > 0) return 'droite';
    if (at >= 0) return 'gauche';
  }
  const index = blocks.indexOf(entry.block);
  const firstBody = blocks.findIndex((b) => b !== entry.block && !FOOTER.includes(b.type) && b.type !== 'spacer');
  return firstBody < 0 || index < firstBody ? 'dessus' : 'dessous';
}

// Recompose la signature autour du logo : les autres éléments gardent leur ordre ; bannière et mentions légales
// restent en bas sur toute la largeur. À gauche / à droite : deux colonnes (logo | texte).
export function placeLogo(template, position) {
  const entry = logoEntry(template);
  if (!entry) return;
  const logo = entry.block;
  const flat = [];
  for (const b of template.blocks || []) {
    if (b === logo) continue;
    if (b.type === 'columns') (b.columns || []).forEach((c) => (c.blocks || []).forEach((x) => { if (x !== logo) flat.push(x); }));
    else flat.push(b);
  }
  let cut = flat.length;
  while (cut > 0 && FOOTER.includes(flat[cut - 1].type)) cut -= 1;
  const body = flat.slice(0, cut);
  const footer = flat.slice(cut);
  let blocks;
  if ((position === 'gauche' || position === 'droite') && body.length) {
    const logoColumn = { widthPx: logo.widthPx, verticalAlign: 'Middle', paddingRightPx: position === 'gauche' ? 16 : 0, blocks: [logo] };
    const textColumn = { widthPx: null, verticalAlign: 'Middle', paddingRightPx: position === 'droite' ? 16 : 0, blocks: body };
    blocks = [{ type: 'columns', columns: position === 'gauche' ? [logoColumn, textColumn] : [textColumn, logoColumn] }, ...footer];
  } else if (position === 'dessous') {
    blocks = [...body, { type: 'spacer', heightPx: 8 }, logo, ...footer];
  } else {
    blocks = [logo, { type: 'spacer', heightPx: 6 }, ...body, ...footer];
  }
  // Pas d'espace doublé : un espace collé au logo déjà présent est retiré.
  blocks = blocks.filter((b, i) => !(b.type === 'spacer' && blocks[i + 1] && blocks[i + 1].type === 'spacer'));
  template.blocks.splice(0, template.blocks.length, ...blocks);
}

// Colonne du logo : sa largeur suit celle du logo.
function syncLogoColumn(template, logo) {
  for (const b of template.blocks || []) {
    if (b.type !== 'columns') continue;
    const column = (b.columns || []).find((c) => (c.blocks || []).includes(logo));
    if (column) column.widthPx = logo.widthPx;
  }
}

// Retirer le logo : s'il était dans une colonne à côté du texte, le texte reprend toute la largeur.
function removeLogo(template) {
  const place = logoPosition(template);
  if (place === 'gauche' || place === 'droite') placeLogo(template, 'dessus');
  const again = logoEntry(template);
  if (!again) return;
  remove(again);
  const blocks = template.blocks;
  if (blocks[0] && blocks[0].type === 'spacer') blocks.shift();
}

// options : template (modifié sur place), commit(kind, key), drawBlocks(), reveal(bloc), announce(message), isExpert().
export function quickPanel({ template, commit, drawBlocks, reveal, announce, isExpert }) {
  const element = h('section', { class: 'tpl-quick', id: 'tpl-quick', 'aria-labelledby': 'tpl-quick-title' });
  let lastKey = null;

  const change = (kind, key) => { drawBlocks(); commit(kind, key); };
  const style = () => { template.style = template.style || {}; return template.style; };
  const colorOf = (key) => String(style()[key] || DEFAULT_STYLE[key]).toUpperCase();
  const row = (label, id, ...content) => h('div', { class: 'tpl-quick-row', id }, h('h3', { class: 'tpl-quick-label', text: label }), h('div', { class: 'tpl-quick-body' }, ...content));
  const thumb = (source, alt, className = 'tpl-quick-thumb') => {
    const url = imageUrl(source);
    return url ? h('img', { class: className, src: url, alt }) : h('span', { class: className + ' tpl-quick-noimage', text: 'Pas d\'image' });
  };
  const smallButton = (text, onclick, attrs = {}) => h('button', { type: 'button', class: 'small', onclick, text, ...attrs });

  // Champ de texte relié à un bloc (la liste détaillée et l'aperçu suivent).
  const boundInput = (block, key, focusKey, { label, placeholder }) => {
    const id = 'tpl-quick-' + focusKey.replace(/[^a-z0-9]+/gi, '-');
    const input = h('input', { type: 'text', id, value: block[key] || '', placeholder, 'data-quick': focusKey });
    input.addEventListener('input', () => { block[key] = input.value; commit('type', 'quick:' + focusKey); });
    return h('div', { class: 'tpl-field' }, h('label', { for: id, text: label }), input);
  };

  // ---------- logo : image, place (à gauche, au-dessus, à droite, en dessous), taille, lien ----------
  function logoRow() {
    const entry = logoEntry(template);
    const addition = template.placement === 'AppendToPersonal';
    if (!entry) {
      if (addition) return null;
      return row('Logo', 'tpl-quick-logo', h('p', { class: 'muted small-text', text: 'Pas de logo.' }),
        imagePicker((img) => {
          const block = { type: 'image', source: img.source, altText: 'Logo', ...fitImage(img.width, img.height, SIZES[1].width, SIZES[1].height) };
          template.blocks.unshift(block);
          placeLogo(template, 'gauche');
          change('structure');
          announce('Logo ajouté à gauche du texte : choisissez sa place et sa taille.');
          draw(true);
        }, 'Ajouter un logo…'));
    }
    const block = entry.block;
    const current = logoPosition(template);
    const position = h('div', { class: 'tpl-logo-places', role: 'radiogroup', 'aria-label': 'Place du logo' },
      POSITIONS.map((p) => {
        const radio = h('input', { type: 'radio', name: 'tpl-logo-place', id: 'tpl-logo-' + p.id, value: p.id, checked: current === p.id });
        radio.addEventListener('change', () => {
          placeLogo(template, p.id);
          change('structure');
          announce('Logo placé ' + p.say + '.');
          draw(true);
          const again = document.getElementById('tpl-logo-' + p.id);
          if (again) again.focus();
        });
        return h('label', { class: 'tpl-logo-place' + (current === p.id ? ' selected' : ''), for: radio.id },
          radio, h('span', { class: 'tpl-logo-sketch tpl-logo-sketch-' + p.id, 'aria-hidden': 'true' }, h('i', { class: 'sk-logo' }), h('i', { class: 'sk-text' })),
          h('span', { text: p.label }));
      }));
    const sizeNow = SIZES.reduce((best, s) => (Math.abs(s.width - block.widthPx) < Math.abs(best.width - block.widthPx) ? s : best), SIZES[0]);
    const size = h('select', { id: 'tpl-logo-size', 'aria-label': 'Taille du logo' }, SIZES.map((s) => h('option', { value: s.id, text: s.label, selected: s === sizeNow })));
    size.addEventListener('change', () => {
      const s = SIZES.find((x) => x.id === size.value);
      const ratio = block.heightPx / Math.max(1, block.widthPx);
      let width = s.width;
      let height = Math.round(width * ratio);
      if (height > s.height) { height = s.height; width = Math.max(20, Math.round(height / ratio)); }
      block.widthPx = width;
      block.heightPx = height;
      syncLogoColumn(template, block);
      change('edit');
      announce('Logo : taille ' + s.label.toLowerCase() + '.');
    });
    const link = h('input', { type: 'url', id: 'tpl-logo-link', value: block.linkUrl || '', placeholder: 'Vide : le logo n\'est pas cliquable', 'data-quick': 'logo:link' });
    link.addEventListener('input', () => { block.linkUrl = link.value.trim() ? link.value.trim() : null; commit('type', 'quick:logo:link'); });
    return row('Logo', 'tpl-quick-logo',
      h('div', { class: 'tpl-quick-line' },
        thumb(block.source, 'Logo actuel'),
        imagePicker((img) => {
          block.source = img.source;
          const s = SIZES.find((x) => x.id === size.value) || SIZES[1];
          Object.assign(block, fitImage(img.width, img.height, s.width, s.height));
          syncLogoColumn(template, block);
          change('edit');
          announce('Logo remplacé.');
          draw(true);
        }, 'Changer le logo…'),
        smallButton('Retirer le logo', () => { removeLogo(template); change('structure'); announce('Logo retiré (Ctrl+Z pour annuler).'); draw(true); })),
      h('div', { class: 'tpl-field' }, h('span', { class: 'tpl-sublabel', id: 'tpl-logo-place-label', text: 'Place du logo' }), position),
      h('div', { class: 'grid-fields tpl-logo-fields' },
        h('div', { class: 'tpl-field' }, h('label', { for: 'tpl-logo-size', text: 'Taille' }), size),
        h('div', { class: 'tpl-field' }, h('label', { for: 'tpl-logo-link', text: 'Lien au clic (facultatif)' }), link)));
  }

  // ---------- coordonnées affichées ----------
  function insertContact(contact) {
    const all = walk(template);
    const rank = (b) => CONTACTS.findIndex((c) => b.type === 'field' && uses(b, c.key));
    const mine = CONTACTS.indexOf(contact);
    const fields = all.filter((e) => e.block.type === 'field');
    let list;
    let index;
    if (fields.length) {
      list = fields[fields.length - 1].list;
      const inList = list.map((b, i) => ({ b, i })).filter((x) => x.b.type === 'field');
      const before = inList.filter((x) => rank(x.b) >= 0 && rank(x.b) < mine);
      index = before.length ? before[before.length - 1].i + 1 : inList[0].i;
    } else {
      const identity = all.find((e) => e.block.type === 'text' && /\{\{\s*displayName\b/.test(e.block.text || ''));
      list = identity ? identity.list : template.blocks;
      let last = -1;
      list.forEach((b, i) => { if (b.type === 'text') last = i; });
      index = last + 1;
    }
    list.splice(index, 0, contact.block());
  }

  function contactsRow() {
    if (template.placement === 'AppendToPersonal') return null;
    const all = walk(template);
    const boxes = CONTACTS.map((contact) => {
      const fields = all.filter((e) => e.block.type === 'field' && uses(e.block, contact.key));
      const inText = all.filter((e) => e.block.type === 'text' && uses(e.block, contact.key));
      const id = 'tpl-quick-contact-' + contact.key;
      const input = h('input', { type: 'checkbox', id, checked: fields.length + inText.length > 0, 'data-contact': contact.key, 'data-focus': 'quick:contact:' + contact.key });
      const locked = !fields.length && inText.length > 0;
      if (locked) {
        input.disabled = true;
        input.title = 'Écrite dans un texte : modifiez ce texte dans la liste des éléments.';
      }
      input.addEventListener('change', () => {
        if (input.checked) insertContact(contact); else fields.forEach(remove);
        change('structure');
        announce(input.checked ? contact.label + ' affiché ; la ligne disparaît d\'elle-même pour les personnes dont l\'information est vide.' : contact.label + ' retiré de la signature.');
        draw(true);
        const again = document.getElementById(id);
        if (again) again.focus();
      });
      return h('span', { class: 'tpl-quick-check' }, h('label', { class: 'check', for: id }, input, contact.label),
        locked ? h('button', { type: 'button', class: 'tpl-link-button small-text', onclick: () => reveal(inText[0].block), text: '(dans un texte)' }) : null);
    });
    return row('Coordonnées affichées', 'tpl-quick-contacts',
      h('div', { class: 'tpl-quick-checks', role: 'group', 'aria-label': 'Coordonnées affichées' }, boxes),
      h('p', { class: 'muted small-text', text: 'Elles viennent de « Personnes et services ». Une ligne vide pour une personne disparaît d\'elle-même.' }));
  }

  // ---------- couleurs ----------
  function colorsRow() {
    const current = { textColor: colorOf('textColor'), accentColor: colorOf('accentColor'), linkColor: colorOf('linkColor') };
    const palettes = h('div', { class: 'tpl-palettes', role: 'group', 'aria-label': 'Couleurs prêtes à l\'emploi' }, PALETTES.map((p) => {
      const pressed = p.style.accentColor === current.accentColor && p.style.linkColor === current.linkColor;
      return h('button', {
        type: 'button', class: 'tpl-palette', 'data-palette': p.id, 'aria-pressed': String(pressed), title: 'Couleurs « ' + p.label + ' » (accent et liens)',
        onclick: () => {
          Object.assign(style(), p.style);
          commit('edit');
          announce('Couleurs « ' + p.label + ' » appliquées.');
          draw(true);
          const again = element.querySelector('[data-palette="' + p.id + '"]');
          if (again) again.focus();
        },
      }, h('span', { class: 'tpl-palette-swatch', style: 'background:' + p.style.accentColor }), h('span', { text: p.label }));
    }));
    const colorField = (key, label, focusKey) => {
      const id = 'tpl-quick-color-' + key;
      const input = h('input', { type: 'color', id, value: current[key].toLowerCase(), 'data-focus': focusKey });
      input.addEventListener('input', () => { style()[key] = input.value.toUpperCase(); commit('type', focusKey); });
      return h('div', { class: 'tpl-field tpl-color-field' }, h('label', { for: id, text: label }), input);
    };
    return row('Couleurs', 'tpl-quick-colors', palettes,
      h('div', { class: 'tpl-quick-colors' },
        colorField('textColor', 'Texte', 'style:text'), colorField('accentColor', 'Accent', 'style:accent'), colorField('linkColor', 'Liens', 'style:links')));
  }

  // ---------- bannière ----------
  function bannerRow() {
    const all = walk(template);
    const entry = all.find((e) => e.block.type === 'banner');
    const addition = template.placement === 'AppendToPersonal';
    if (!entry) {
      return row('Bannière', 'tpl-quick-banner',
        h('p', { class: 'muted small-text', text: addition ? 'Pas de bannière.' : 'Pas de bannière : vous pouvez en ajouter une en bas de la signature (événement, campagne).' }),
        imagePicker((img) => {
          const block = { type: 'banner', source: img.source, altText: '', linkUrl: '', ...fitImage(img.width, img.height, 600, 300) };
          const list = template.blocks;
          let at = list.length;
          while (at > 0 && list[at - 1].type === 'disclaimer') at -= 1;
          list.splice(at, 0, block);
          change('structure');
          announce('Bannière ajoutée : indiquez son texte ; un lien au clic est facultatif.');
          draw(true);
          const text = element.querySelector('[data-quick="banner:alt"]');
          if (text) text.focus();
        }, 'Ajouter une bannière…'));
    }
    const block = entry.block;
    return row('Bannière', 'tpl-quick-banner',
      h('div', { class: 'tpl-quick-line' },
        thumb(block.source, 'Bannière actuelle', 'tpl-quick-thumb tpl-quick-banner-thumb'),
        imagePicker((img) => {
          block.source = img.source;
          Object.assign(block, fitImage(img.width, img.height, 600, 300));
          change('edit');
          announce('Image de la bannière remplacée.');
          draw(true);
        }, 'Changer l\'image…'),
        smallButton('Retirer la bannière', () => { remove(entry); change('structure'); announce('Bannière retirée (Ctrl+Z pour annuler).'); draw(true); }),
        h('button', { type: 'button', class: 'small ghost', onclick: () => reveal(block), text: 'Taille…' })),
      h('div', { class: 'grid-fields tpl-quick-banner-fields' },
        boundInput(block, 'altText', 'banner:alt', { label: 'Texte de la bannière', placeholder: 'Ex. : Portes ouvertes du 1er au 15 mars' }),
        boundInput(block, 'linkUrl', 'banner:link', { label: 'Adresse ouverte au clic (facultatif)', placeholder: 'Vide : la bannière n\'est pas cliquable' })));
  }

  // ---------- images à retirer de la signature personnelle ----------
  function removedRow() {
    if (template.placement !== 'AppendToPersonal') return null;
    const removed = Array.isArray(template.removeImages) ? template.removeImages : [];
    // Toutes les images : utile quand chacun a un logo différent selon l'époque où il a écrit sa signature.
    const all = h('input', { type: 'checkbox', id: 'tpl-remove-all', checked: Boolean(template.removeAllImages) });
    all.addEventListener('change', () => { template.removeAllImages = all.checked; commit('edit'); draw(true); });
    const allRow = h('label', { class: 'check', for: 'tpl-remove-all' }, all, h('span', { text: 'Retirer toutes les images de leur signature (le texte est conservé)' }));
    if (template.removeAllImages) {
      return h('div', { class: 'tpl-quick-row tpl-removed', id: 'tpl-removed' },
        h('h3', { class: 'tpl-quick-label', text: 'Images à retirer de leur signature' }),
        h('div', { class: 'tpl-quick-body' }, allRow,
          h('p', { class: 'muted small-text', id: 'tpl-remove-all-note', text: 'Toutes les images de la signature personnelle de chacun sont retirées : anciens logos (quelle que soit leur version), photo, icônes. Le nom, la fonction, le téléphone et les liens écrits restent.' })));
    }
    const picker = removed.length < 10 ? imagePicker((img) => {
      const name = String(img.source || '').replace(/^asset:/, '');
      if (!name || removed.includes(name)) return;
      template.removeImages = [...removed, name];
      commit('edit');
      draw(true);
    }, removed.length ? 'Ajouter une autre image…' : 'Choisir l\'image à retirer…') : null;
    return h('div', { class: 'tpl-quick-row tpl-removed', id: 'tpl-removed' },
      h('h3', { class: 'tpl-quick-label', text: 'Images à retirer de leur signature' }),
      h('div', { class: 'tpl-quick-body' },
        h('div', { class: 'tpl-inline-row' },
          h('span', { class: 'muted small-text', text: removed.length ? 'Recherchées dans la signature personnelle de chacun et retirées ; le texte est conservé.' : 'Facultatif : par exemple l\'ancien logo que chacun a recopié dans sa signature.' }),
          helpTip(['Déposez le fichier d\'origine de l\'image (l\'ancien logo…). Le PC la retire quand il la reconnaît, même si Outlook l\'a réenregistrée ou redimensionnée.',
            'Le texte de la signature personnelle (nom, fonction, téléphone…) n\'est jamais modifié.'], { label: 'À quoi sert « Images à retirer » ?' })),
        removed.length ? h('ul', { class: 'tpl-removed-images', id: 'tpl-removed-images' }, removed.map((name) => h('li', {},
          h('span', { class: 'tpl-removed-pair' },
            h('img', { src: '/api/assets/' + encodeURIComponent(name), alt: 'Image recherchée', class: 'tpl-removed-thumb' }),
            h('span', { class: 'tpl-removed-arrow', 'aria-hidden': 'true', text: '→' }),
            h('span', { class: 'small-text tpl-removed-after', text: 'retirée' })),
          h('button', { type: 'button', class: 'small', 'aria-label': 'Ne plus retirer cette image', text: 'Ne plus la retirer', onclick: () => { template.removeImages = removed.filter((n) => n !== name); commit('edit'); draw(true); } })))) : null,
        picker ? h('div', { class: 'row' }, picker) : null,
        allRow));
  }

  // Clé des informations montrées : le panneau n'est redessiné que si elles changent (pas à chaque frappe ailleurs).
  function keyOf() {
    const all = walk(template);
    return JSON.stringify([template.placement, isExpert(), template.style, template.removeImages, Boolean(template.removeAllImages),
      all.filter((e) => ['image', 'banner'].includes(e.block.type)).map((e) => [e.block.type, e.block.source, e.block.altText, e.block.linkUrl]),
      CONTACTS.map((c) => all.filter((e) => uses(e.block, c.key)).map((e) => e.block.type))]);
  }

  function draw(force = false) {
    const key = keyOf();
    if (!force && key === lastKey) return;
    lastKey = key;
    if (isExpert()) {
      element.replaceChildren(h('h2', { id: 'tpl-quick-title', class: 'tpl-quick-title', text: 'Ce qui apparaît dans la signature' }),
        h('p', { class: 'muted small-text', text: 'Réglages indisponibles en mode expert : la signature est écrite en HTML (voir « Réglages avancés », en bas).' }));
      return;
    }
    const addition = template.placement === 'AppendToPersonal';
    element.replaceChildren(
      h('div', { class: 'tpl-quick-head' },
        h('h2', { id: 'tpl-quick-title', class: 'tpl-quick-title', text: addition ? 'Ce qui s\'ajoute sous la signature' : 'Ce qui apparaît dans la signature' }),
        h('p', { class: 'muted small-text', text: 'Chaque changement se voit aussitôt dans l\'aperçu. Pour régler un élément précis : « Mise en page détaillée », plus bas.' })),
      ...(addition ? [bannerRow(), removedRow(), logoRow(), colorsRow()] : [logoRow(), contactsRow(), colorsRow(), bannerRow()]).filter(Boolean));
  }

  return { element, draw };
}
