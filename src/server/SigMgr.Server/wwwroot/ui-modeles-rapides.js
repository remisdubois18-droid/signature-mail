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

  // ---------- logo ----------
  function logoRow() {
    const all = walk(template);
    const entry = all.find((e) => e.block.type === 'image' && /logo/i.test(e.block.altText || '')) || all.find((e) => e.block.type === 'image');
    const addition = template.placement === 'AppendToPersonal';
    if (!entry) {
      if (addition) return null;
      return row('Logo', 'tpl-quick-logo', h('p', { class: 'muted small-text', text: 'Pas de logo.' }),
        imagePicker((img) => {
          const block = { type: 'image', source: img.source, altText: 'Logo', ...fitImage(img.width, img.height, 200, 80) };
          const first = template.blocks[0];
          if (first && first.type === 'columns' && first.columns && first.columns[0]) first.columns[0].blocks.unshift(block); else template.blocks.unshift(block);
          change('structure');
          announce('Logo ajouté en haut de la signature.');
          draw(true);
        }, 'Ajouter un logo…'));
    }
    const block = entry.block;
    return row('Logo', 'tpl-quick-logo',
      h('div', { class: 'tpl-quick-line' },
        thumb(block.source, 'Logo actuel'),
        imagePicker((img) => {
          block.source = img.source;
          Object.assign(block, fitImage(img.width, img.height, 200, 80));
          change('edit');
          announce('Logo remplacé.');
          draw(true);
        }, 'Changer le logo…'),
        smallButton('Retirer le logo', () => { remove(entry); change('structure'); announce('Logo retiré (Ctrl+Z pour annuler).'); draw(true); }),
        h('button', { type: 'button', class: 'small ghost', onclick: () => reveal(block), text: 'Taille et lien…' })));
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
          const block = { type: 'banner', source: img.source, altText: '', linkUrl: 'https://', ...fitImage(img.width, img.height, 600, 300) };
          const list = template.blocks;
          let at = list.length;
          while (at > 0 && list[at - 1].type === 'disclaimer') at -= 1;
          list.splice(at, 0, block);
          change('structure');
          announce('Bannière ajoutée : indiquez son texte et l\'adresse ouverte au clic.');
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
        boundInput(block, 'linkUrl', 'banner:link', { label: 'Adresse ouverte au clic', placeholder: 'https://www.votre-site.fr/evenement' })));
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
      element.replaceChildren(h('h2', { id: 'tpl-quick-title', class: 'tpl-quick-title', text: 'Réglages rapides' }),
        h('p', { class: 'muted small-text', text: 'Indisponibles en mode expert : la signature est écrite en HTML (voir « Réglages avancés »).' }));
      return;
    }
    const addition = template.placement === 'AppendToPersonal';
    element.replaceChildren(
      h('div', { class: 'tpl-quick-head' },
        h('h2', { id: 'tpl-quick-title', class: 'tpl-quick-title', text: 'Réglages rapides' }),
        h('p', { class: 'muted small-text', text: 'Les changements les plus courants ; le détail de chaque élément est dans « Contenu de la signature ».' })),
      ...(addition ? [bannerRow(), removedRow(), logoRow(), colorsRow()] : [logoRow(), contactsRow(), colorsRow(), bannerRow()]).filter(Boolean));
  }

  return { element, draw };
}
