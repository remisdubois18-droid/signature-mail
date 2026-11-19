import { FIELDS, FONTS, BLOCK_TYPES, LINK_KINDS, state, h, api, toast, debounce, issuesList, fitImage, imagePicker, previewFrame, personName, refreshStatus } from './core.js';

// ---------- vue : modèles ----------

export async function renderTemplates(main, id) {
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

export async function renderTemplateEditor(main, id) {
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
