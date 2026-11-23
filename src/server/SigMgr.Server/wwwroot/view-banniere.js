// Assistants « Ajouter une bannière » (#/banniere) et « Retirer ou remplacer une image » (#/image), reprise d'un
// brouillon ou modification d'une campagne (#/banniere/<id>, #/image/<id>). Un parcours continu, sur une page :
// 1. les images, aussitôt montrées sous un exemple de signature ; 2. qui les reçoit ; 3. quand ; 4. bilan en français
// courant, calculé sur les données réelles, d'où l'on corrige chaque point ; puis « Enregistrer pour plus tard » ou
// « Confirmer l'envoi aux PC ». La bannière et sa règle sont enregistrées ensemble (POST /api/ajouts) ; un brouillon ne
// part jamais tant que l'envoi ne le nomme pas (publishNow({ ready })).
// Plusieurs images à la fois : ajoutées l'une sous l'autre ou côte à côte ; à retirer, une ou plusieurs images précises
// (anciens logos différents selon l'époque de chaque signature) ou toutes les images de la signature de chacun.
import {
  state, h, api, icon, notify, setLeaveGuard, publishNow, refreshStatus, uploadImage, fitImage, unavailable, showAssets,
  confirmDialog,
} from './core.js';
import {
  audiencePicker, periodPicker, bannerPreview, personalExampleHtml, periodSentence, plural, stateBadge, ruleState,
  stampText, audienceText, longDayText, removesImages,
} from './ui-commun.js';

export function renderBanniere(main, detail, params) { return renderAssistant(main, detail, 'banniere', params); }
export function renderImage(main, detail, params) { return renderAssistant(main, detail, 'image', params); }

// Nombre d'images ajoutées en une fois (bannière ou remplacement) et d'images précises à retirer (limite du serveur).
const MAX_NEW_IMAGES = 6;
const MAX_OLD_IMAGES = 10;
// Côte à côte : 3 images au plus par ligne (au-delà, une ligne de plus).
const PER_ROW = 3;

const assetUrl = (source) => showAssets('"' + (source || '') + '"').slice(1, -1);
const assetName = (source) => String(source || '').replace(/^asset:/, '');
const extension = (source) => (String(source || '').match(/\.(png|jpg|gif)$/i) || [])[1] || '';
const niceName = (file) => {
  const base = String(file || '').replace(/\.[a-z0-9]+$/i, '').replace(/[_-]+/g, ' ').trim();
  return base ? base.charAt(0).toUpperCase() + base.slice(1) : '';
};

function newRule() {
  return {
    id: '', name: '', layer: 'Addition', action: 'ApplyTemplate', enabled: true, lock: 'Enforced', draft: true,
    target: { kind: 'All', value: null }, alsoTargets: null, exclusions: [], validFrom: null, validUntil: null,
    priority: 0, templateId: null,
  };
}

function newTemplate() {
  return { id: '', name: '', placement: 'AppendToPersonal', blocks: [], removeImages: [] };
}

// Images d'une bannière enregistrée (au premier niveau ou dans des colonnes : côte à côte).
const isImageBlock = (b) => b && (b.type === 'image' || b.type === 'banner');
const toImage = (b) => ({ source: b.source, width: b.widthPx, height: b.heightPx, widthPx: b.widthPx || null, link: b.linkUrl || '', alt: b.altText || '' });
function imagesOf(blocks) {
  const images = [];
  let row = false;
  for (const b of blocks || []) {
    if (isImageBlock(b)) images.push(toImage(b));
    else if (b.type === 'columns') {
      for (const c of b.columns || []) for (const x of c.blocks || []) if (isImageBlock(x)) { images.push(toImage(x)); row = true; }
    }
  }
  return { images, layout: row && images.length > 1 ? 'row' : 'column' };
}
const imagesKey = (ctx) => JSON.stringify([ctx.images.length > 1 ? ctx.layout : 'column', ctx.images.map((i) => [i.source, i.link, i.alt, i.widthPx])]);

// Reprise d'une bannière existante (brouillon, campagne, ou bannière du catalogue à donner à des destinataires).
function loadTemplate(ctx, t) {
  ctx.template = { ...t, placement: 'AppendToPersonal' };
  const found = imagesOf(t.blocks);
  ctx.images = found.images;
  ctx.layout = found.layout;
  ctx.removeAll = Boolean(t.removeAllImages);
  ctx.oldImages = (t.removeImages || []).map((name) => ({ source: 'asset:' + name }));
  ctx.replace = ctx.images.length > 0;
  ctx.nameTouched = Boolean((t.name || '').trim());
  // Bannière mise en page dans l'éditeur (texte, autres éléments…) : gardée telle quelle tant que ses images ne changent pas ici.
  ctx.original = { blocks: t.blocks || [], key: imagesKey(ctx) };
}

// params « modele » : bannière déjà dans le catalogue, à donner à des destinataires (« Choisir les destinataires »).
async function renderAssistant(main, detail, mode, params) {
  const ctx = {
    mode, main, ruleId: detail || null, rule: newRule(), template: newTemplate(), stamp: null, sent: null,
    images: [], layout: 'column', oldImages: [], removeAll: false, replace: false, nameTouched: false,
    bilan: null, bilanError: null, examplePerson: null, saving: false, sharedWith: [],
  };

  if (ctx.ruleId) {
    const r = await api('GET', '/api/ajouts/' + encodeURIComponent(ctx.ruleId));
    if (!r.ok) {
      main.replaceChildren(unavailable({ title: 'Introuvable', text: (r.data && r.data.message) || 'cette bannière n\'existe plus.', onRetry: () => renderAssistant(main, detail, mode) }));
      return;
    }
    ctx.rule = r.data.rule;
    ctx.stamp = r.data.stamp;
    ctx.sent = r.data.state;
    ctx.sharedWith = r.data.sharedWith || [];
    const template = r.data.template || newTemplate();
    // Une bannière qui retire des images s'ouvre dans l'assistant « Retirer ou remplacer une image ».
    if (mode === 'banniere' && removesImages(template)) { location.replace('#/image/' + encodeURIComponent(ctx.ruleId)); return; }
    loadTemplate(ctx, template);
  } else if (params && params.get('modele')) {
    const r = await api('GET', '/api/templates/' + encodeURIComponent(params.get('modele')));
    if (r.ok && r.data) loadTemplate(ctx, r.data);
  }
  if (mode === 'image' && !ctx.nameTouched) ctx.template.name = autoName(ctx);

  ctx.saved = snapshot(ctx);
  setLeaveGuard(() => (isDirty(ctx) ? (mode === 'image' ? 'Le retrait d\'image n\'est pas enregistré.' : 'La bannière n\'est pas enregistrée.') : null),
    { save: async () => save(ctx, { draft: ctx.sent === null || ctx.sent === 'draft' || ctx.rule.draft }) });
  draw(ctx);
  scheduleBilan(ctx, 0);
}

// Nom proposé tant que la personne n'en a pas écrit un (il n'apparaît pas dans la signature).
function autoName(ctx) {
  if (ctx.mode !== 'image') return ctx.template.name || '';
  if (ctx.removeAll) return ctx.replace ? 'Nouvelle image à la place des anciennes' : 'Retrait de toutes les images';
  if (ctx.oldImages.length > 1) return 'Retrait des anciens logos';
  if (ctx.oldImages.length === 1 && ctx.oldImages[0].fileName) return 'Retrait : ' + niceName(ctx.oldImages[0].fileName);
  return 'Retrait de l\'ancien logo';
}

// ---------- état ----------

const withNewImages = (ctx) => ctx.mode === 'banniere' || ctx.replace;

// Taille affichée : celle choisie, sinon adaptée (600 px de large au plus ; côte à côte, la ligne entière tient en 600 px).
function sizeOf(ctx, img) {
  const row = ctx.layout === 'row' && ctx.images.length > 1;
  const perRow = Math.min(PER_ROW, ctx.images.length);
  const maxWidth = row ? Math.floor((600 - 12 * (perRow - 1)) / perRow) : 600;
  const width = Math.min(600, img.widthPx || fitImage(img.width, img.height, maxWidth, row ? 200 : 400).widthPx);
  return { widthPx: width, heightPx: Math.max(1, Math.min(400, Math.round(img.height * (width / img.width)))) };
}

function imageBlock(ctx, img, name) {
  const size = sizeOf(ctx, img);
  return { type: 'image', source: img.source, altText: ((img.alt || '').trim() || name || 'Bannière'), widthPx: size.widthPx, heightPx: size.heightPx, linkUrl: (img.link || '').trim() || null };
}

function imageBlocks(ctx, name) {
  const blocks = [{ type: 'spacer', heightPx: 8 }];
  if (ctx.layout === 'row' && ctx.images.length > 1) {
    for (let i = 0; i < ctx.images.length; i += PER_ROW) {
      const group = ctx.images.slice(i, i + PER_ROW);
      if (i) blocks.push({ type: 'spacer', heightPx: 6 });
      blocks.push({ type: 'columns', columns: group.map((img, k) => ({ verticalAlign: 'Middle', paddingRightPx: k < group.length - 1 ? 12 : 0, blocks: [imageBlock(ctx, img, name)] })) });
    }
  } else {
    ctx.images.forEach((img, i) => {
      if (i) blocks.push({ type: 'spacer', heightPx: 6 });
      blocks.push(imageBlock(ctx, img, name));
    });
  }
  return blocks;
}

function buildTemplate(ctx) {
  const t = JSON.parse(JSON.stringify(ctx.template));
  t.placement = 'AppendToPersonal';
  t.name = (t.name || '').trim();
  const adds = withNewImages(ctx) && ctx.images.length > 0;
  const o = ctx.original;
  t.blocks = !adds ? [] : (o && o.key === imagesKey(ctx) ? o.blocks : imageBlocks(ctx, t.name));
  if (ctx.mode === 'image') {
    t.removeAllImages = ctx.removeAll;
    t.removeImages = ctx.removeAll ? [] : ctx.oldImages.map((i) => assetName(i.source));
  } else {
    t.removeImages = t.removeImages || [];
  }
  if (!t.removeAllImages) delete t.removeAllImages;
  return t;
}

function buildRule(ctx, draft) {
  const r = JSON.parse(JSON.stringify(ctx.rule));
  r.layer = 'Addition';
  r.action = 'ApplyTemplate';
  r.name = (ctx.template.name || '').trim();
  if (draft !== undefined) r.draft = draft;
  return r;
}

const snapshot = (ctx) => JSON.stringify({ t: buildTemplate(ctx), r: buildRule(ctx) });
const isDirty = (ctx) => snapshot(ctx) !== ctx.saved;

function ready(ctx) {
  const missing = [];
  if (ctx.mode === 'banniere' && !ctx.images.length) missing.push({ step: 'step-image', text: 'Choisissez l\'image de la bannière.' });
  if (ctx.mode === 'image' && !ctx.removeAll && !ctx.oldImages.length) missing.push({ step: 'step-image', text: 'Choisissez l\'image à retirer, ou « Toutes les images de leur signature ».' });
  if (ctx.mode === 'image' && ctx.replace && !ctx.images.length) missing.push({ step: 'step-image', text: 'Choisissez la nouvelle image, ou « Les retirer seulement ».' });
  if (!(ctx.template.name || '').trim()) missing.push({ step: 'step-image', text: 'Donnez un nom (il n\'apparaît pas dans la signature).' });
  const t = ctx.rule.target || {};
  if (t.kind !== 'All' && !t.value) missing.push({ step: 'step-qui', text: 'Choisissez au moins un groupe ou une personne.' });
  if (ctx.periodInvalid) missing.push({ step: 'step-quand', text: 'Vérifiez les dates.' });
  return missing;
}

// ---------- bilan (données réelles) ----------

let bilanTimer = null;
let bilanToken = 0;
function scheduleBilan(ctx, delay = 350) {
  clearTimeout(bilanTimer);
  bilanTimer = setTimeout(() => refreshBilan(ctx), delay);
}

async function refreshBilan(ctx) {
  const token = ++bilanToken;
  const hasContent = ctx.mode === 'banniere' ? ctx.images.length > 0 : (ctx.removeAll || ctx.oldImages.length > 0);
  const template = buildTemplate(ctx);
  if (!template.name) template.name = ctx.mode === 'image' ? 'Image retirée' : 'Bannière';
  const body = { rule: buildRule(ctx, false), template: hasContent ? template : { ...template, blocks: [{ type: 'spacer', heightPx: 1 }] }, personId: ctx.examplePerson };
  const r = await api('POST', '/api/ajouts/bilan', body);
  if (token !== bilanToken) return;
  ctx.bilan = r.ok ? r.data : null;
  ctx.bilanError = r.ok ? null : (r.data && r.data.message) || 'Bilan indisponible.';
  drawLive(ctx);
}

// ---------- affichage ----------

function draw(ctx) {
  const { mode } = ctx;
  const title = ctx.ruleId ? (ctx.template.name || (mode === 'image' ? 'Image retirée' : 'Bannière')) : (mode === 'image' ? 'Retirer ou remplacer une image' : 'Ajouter une bannière');
  const st = ctx.ruleId ? ruleState(ctx.rule, ctx.sent) : null;
  const head = h('div', { class: 'page-head assistant-head' },
    h('div', { class: 'page-head-text' },
      h('h1', { id: 'assistant-title' }, h('span', { text: title }), st ? [' ', stateBadge(st)] : null),
      h('p', { class: 'muted', text: mode === 'image'
        ? 'Les anciennes images (un logo, plusieurs logos différents, ou toutes les images) sont retirées de la signature de chacun ; son texte est conservé.'
        : 'Une ou plusieurs images ajoutées sous la signature de chacun : rien d\'autre n\'est modifié.' }),
      ctx.stamp ? h('p', { class: 'muted small-text', text: (ctx.rule.draft ? 'Brouillon ' : 'Dernière modification ') + stampText(ctx.stamp, { verb: '' }).trim() }) : null),
    ctx.ruleId ? h('a', { class: 'btn-link', href: '#/campagne/' + encodeURIComponent(ctx.ruleId), text: 'Voir la fiche' }) : null);

  const steps = h('div', { class: 'assistant-steps' },
    mode === 'image' ? stepImageRemoval(ctx) : stepBanner(ctx),
    stepAudience(ctx),
    stepPeriod(ctx),
    stepBilan(ctx));
  const preview = h('aside', { class: 'assistant-preview', id: 'assistant-preview', 'aria-label': 'Aperçu' },
    h('h2', { text: 'Aperçu' }), h('div', { id: 'preview-body' }));
  ctx.main.replaceChildren(head, h('div', { class: 'assistant' }, steps, preview));
  drawLive(ctx);
}

function step(id, number, title, ...content) {
  return h('section', { class: 'card assistant-step', id, 'aria-labelledby': id + '-title' },
    h('h2', { id: id + '-title', class: 'step-title' }, h('span', { class: 'step-number', 'aria-hidden': 'true', text: String(number) }), h('span', { text: title })),
    ...content);
}

// Dépôt d'images : clic, clavier ou glisser-déposer ; plusieurs fichiers à la fois si « multiple ».
function dropZone({ id, label, hint, onFiles, multiple = true, compact = false }) {
  const input = h('input', { type: 'file', accept: 'image/png,image/jpeg,image/gif', hidden: true, id: id + '-file', multiple: multiple || undefined });
  const zone = h('div', { class: 'dropzone' + (compact ? ' compact' : ''), id, role: 'button', tabindex: '0', 'aria-describedby': id + '-hint' },
    icon('image'), h('strong', { text: label }), h('span', { class: 'muted small-text', id: id + '-hint', text: hint }));
  const pick = () => input.click();
  zone.addEventListener('click', pick);
  zone.addEventListener('keydown', (e) => { if (e.key === 'Enter' || e.key === ' ') { e.preventDefault(); pick(); } });
  zone.addEventListener('dragover', (e) => { e.preventDefault(); zone.classList.add('over'); });
  zone.addEventListener('dragleave', () => zone.classList.remove('over'));
  zone.addEventListener('drop', (e) => {
    e.preventDefault();
    zone.classList.remove('over');
    const files = [...((e.dataTransfer && e.dataTransfer.files) || [])];
    if (files.length) onFiles(multiple ? files : files.slice(0, 1));
  });
  input.addEventListener('change', () => { const files = [...input.files]; input.value = ''; if (files.length) onFiles(files); });
  return h('div', {}, zone, input);
}

async function receive(file) {
  const result = await uploadImage(file);
  return result ? { source: result.source, width: result.width, height: result.height, fileName: file.name } : null;
}

// Envoie les fichiers un par un (dans l'ordre choisi), sans dépasser la limite.
async function receiveAll(files, room) {
  const out = [];
  for (const f of files.slice(0, Math.max(0, room))) {
    const img = await receive(f);
    if (img) out.push(img);
  }
  if (files.length > room) notify(plural(files.length - Math.max(0, room), 'image n\'a pas été ajoutée', 'images n\'ont pas été ajoutées') + ' : la limite est atteinte.', { kind: 'warning' });
  return out;
}

// Liste des images ajoutées (bannière, ou nouvelles images d'un remplacement) : ordre, lien, taille, disposition.
function newImagesEditor(ctx, { prefix, redraw }) {
  const changed = (full) => { if (full) redraw(); drawLive(ctx); scheduleBilan(ctx, full ? 0 : 350); };
  const parts = [];
  const many = ctx.images.length > 1;
  if (ctx.images.length) {
    parts.push(h('ol', { class: 'image-list', id: prefix + '-images', 'aria-label': ctx.mode === 'image' ? 'Nouvelles images' : 'Images de la bannière' },
      ctx.images.map((img, i) => {
        const n = i + 1;
        const size = sizeOf(ctx, img);
        const link = h('input', { type: 'url', id: prefix + '-link-' + n, maxlength: 300, value: img.link, placeholder: 'https://…' });
        link.addEventListener('input', () => { img.link = link.value; changed(false); });
        const width = h('input', { type: 'number', id: prefix + '-width-' + n, min: 20, max: 600, step: 10, value: size.widthPx });
        width.addEventListener('change', () => { const v = Number(width.value); img.widthPx = v >= 20 && v <= 600 ? v : null; changed(false); });
        const alt = h('input', { type: 'text', id: prefix + '-alt-' + n, maxlength: 200, value: img.alt, placeholder: 'Par défaut : le nom de la bannière' });
        alt.addEventListener('input', () => { img.alt = alt.value; changed(false); });
        const swap = h('input', { type: 'file', accept: 'image/png,image/jpeg,image/gif', hidden: true });
        swap.addEventListener('change', async () => {
          const f = swap.files[0];
          swap.value = '';
          const got = f ? await receive(f) : null;
          if (got) { ctx.images[i] = { ...got, link: img.link, alt: img.alt, widthPx: null }; changed(true); }
        });
        const move = (delta) => { const j = i + delta; [ctx.images[i], ctx.images[j]] = [ctx.images[j], ctx.images[i]]; changed(true); };
        return h('li', { class: 'chosen-image' },
          h('img', { src: assetUrl(img.source), alt: many ? 'Image ' + n : 'Image choisie', class: 'chosen-thumb', id: i === 0 ? prefix + '-thumb' : prefix + '-thumb-' + n }),
          h('div', { class: 'chosen-text' },
            h('strong', { text: many ? 'Image ' + n : (ctx.mode === 'image' ? 'Nouvelle image' : 'Image choisie') }),
            h('span', { class: 'muted small-text', text: (img.width && img.height ? img.width + ' × ' + img.height + ' pixels' : '') + (ctx.mode === 'image' && !many ? ' — ajoutée sous la signature de chacun (pas à l\'emplacement exact de l\'ancienne).' : '') }),
            h('div', { class: 'field compact-field' }, h('label', { for: prefix + '-link-' + n }, 'Lien ouvert au clic ', h('span', { class: 'muted', text: '(facultatif)' })), link),
            h('details', { class: 'fold' }, h('summary', { text: 'Taille, texte de remplacement' }),
              h('div', { class: 'field' }, h('label', { for: prefix + '-width-' + n, text: 'Largeur affichée (pixels, 600 au plus)' }), width),
              h('div', { class: 'field' }, h('label', { for: prefix + '-alt-' + n, text: 'Texte affiché si l\'image est bloquée' }), alt)),
            h('div', { class: 'row image-actions' },
              swap,
              h('button', { type: 'button', class: 'small', id: i === 0 ? prefix + '-change' : undefined, text: 'Changer d\'image', onclick: () => swap.click() }),
              many && i > 0 ? h('button', { type: 'button', class: 'small', 'aria-label': 'Monter l\'image ' + n, text: '↑ Monter', onclick: () => move(-1) }) : null,
              many && i < ctx.images.length - 1 ? h('button', { type: 'button', class: 'small', 'aria-label': 'Descendre l\'image ' + n, text: '↓ Descendre', onclick: () => move(1) }) : null,
              h('button', { type: 'button', class: 'small ghost danger-text', id: prefix + '-remove-' + n, text: 'Enlever', onclick: () => { ctx.images.splice(i, 1); changed(true); } }))));
      })));
  }
  if (many) {
    const radio = (value, label) => h('label', { class: 'uc-choice' + (ctx.layout === value ? ' selected' : '') },
      h('input', { type: 'radio', name: prefix + '-layout', id: prefix + '-layout-' + value, checked: ctx.layout === value, onchange: () => { ctx.layout = value; changed(true); } }),
      h('span', { text: label }));
    parts.push(h('div', { class: 'field' }, h('span', { class: 'field-label', text: 'Disposition' }),
      h('div', { class: 'uc-choice-row', role: 'radiogroup', 'aria-label': 'Disposition des images' }, radio('column', 'L\'une sous l\'autre'), radio('row', 'Côte à côte')),
      h('p', { class: 'help', text: 'Côte à côte : ' + PER_ROW + ' images au plus par ligne, la ligne tient en 600 pixels de large.' })));
  }
  if (ctx.images.length < MAX_NEW_IMAGES) {
    const first = !ctx.images.length;
    parts.push(dropZone({
      id: prefix + '-drop', compact: !first,
      label: first ? (ctx.mode === 'image' ? 'Déposez la nouvelle image' : 'Déposez l\'image ici, ou cliquez pour la choisir') : 'Ajouter une autre image',
      hint: first
        ? (ctx.mode === 'image' ? 'Elle s\'ajoutera sous la signature de chacun. Plusieurs images ? Déposez-les ensemble.' : 'PNG, JPG ou GIF, 1 Mo au plus. Elle s\'affichera sous la signature de chacun. Plusieurs images ? Déposez-les ensemble.')
        : 'Jusqu\'à ' + MAX_NEW_IMAGES + ' images, dans l\'ordre de la liste.',
      onFiles: async (files) => {
        const got = await receiveAll(files, MAX_NEW_IMAGES - ctx.images.length);
        if (!got.length) return;
        ctx.images.push(...got.map((g) => ({ ...g, link: '', alt: '', widthPx: null })));
        if (ctx.mode === 'banniere' && !(ctx.template.name || '').trim()) ctx.template.name = niceName(got[0].fileName);
        changed(true);
        const name = document.getElementById(ctx.mode === 'image' ? 'img-name' : 'ban-name');
        if (name && first && ctx.mode === 'banniere') name.focus();
      },
    }));
  }
  return parts;
}

function stepBanner(ctx) {
  const box = h('div', { class: 'step-body' });
  const drawBody = () => {
    const parts = newImagesEditor(ctx, { prefix: 'ban', redraw: drawBody });
    if (ctx.images.length) {
      const name = h('input', { type: 'text', id: 'ban-name', maxlength: 100, value: ctx.template.name || '', required: true, placeholder: 'Par exemple : Noël 2026' });
      name.addEventListener('input', () => { ctx.template.name = name.value; drawLive(ctx); scheduleBilan(ctx); });
      parts.push(h('div', { class: 'field' }, h('label', { for: 'ban-name', text: 'Nom de la bannière' }), name, h('p', { class: 'help', text: 'Pour la retrouver ; il n\'apparaît pas dans la signature.' })));
    }
    box.replaceChildren(...parts);
  };
  drawBody();
  return step('step-image', 1, 'Votre bannière', box);
}

function stepImageRemoval(ctx) {
  const box = h('div', { class: 'step-body' });
  const certainty = (source) => (extension(source).toLowerCase() === 'png'
    ? 'Image PNG : reconnue même si Outlook l\'a réenregistrée ou redimensionnée (le PC compare son aspect).'
    : 'Image ' + extension(source).toUpperCase() + ' : reconnue seulement si chacun a recopié exactement ce fichier. Une copie réenregistrée ne sera pas reconnue : elle restera en place.');
  const rename = () => { if (!ctx.nameTouched) ctx.template.name = autoName(ctx); };
  const changed = () => { rename(); drawBody(); drawLive(ctx); scheduleBilan(ctx, 0); };
  const drawBody = () => {
    const parts = [];
    const choice = (name, value, current, label, id, onPick) => h('label', { class: 'uc-choice' + (current === value ? ' selected' : '') },
      h('input', { type: 'radio', name, id, checked: current === value, onchange: () => onPick(value) }),
      h('span', { text: label }));
    // Quelles images ? Précises (un ou plusieurs anciens logos), ou toutes.
    parts.push(h('div', { class: 'field' }, h('span', { class: 'field-label', text: 'Quelles images retirer ?' }),
      h('div', { class: 'uc-choice-row', role: 'radiogroup', 'aria-label': 'Quelles images retirer ?' },
        choice('img-which', false, ctx.removeAll, 'Une ou plusieurs images précises', 'img-which-some', (v) => { ctx.removeAll = v; changed(); }),
        choice('img-which', true, ctx.removeAll, 'Toutes les images de leur signature', 'img-which-all', (v) => { ctx.removeAll = v; changed(); }))));

    if (ctx.removeAll) {
      parts.push(h('div', { class: 'warning-box remove-all', id: 'old-all', role: 'note' },
        h('p', {}, h('strong', { text: 'Toutes les images de la signature de chacun seront retirées' }), ' : anciens logos (quelle que soit leur version), photo, icônes de réseaux sociaux, images en ligne.'),
        h('p', { class: 'small-text', text: 'Utile quand les signatures ont été faites à des époques différentes, avec des logos différents. Si certaines personnes ont une photo à garder, choisissez plutôt « Une ou plusieurs images précises ».' })));
      parts.push(h('p', { class: 'keep-line', id: 'old-keep' }, icon('ok'), h('span', { text: 'Conservé : le texte de chacun (nom, fonction, téléphone…), ses liens écrits et sa mise en forme.' })));
    } else {
      if (ctx.oldImages.length) {
        parts.push(h('ol', { class: 'image-list', id: 'old-images', 'aria-label': 'Images à retirer' }, ctx.oldImages.map((img, i) => {
          const n = i + 1;
          return h('li', { class: 'chosen-image old' },
            h('img', { src: assetUrl(img.source), alt: 'Image recherchée ' + n, class: 'chosen-thumb', id: i === 0 ? 'old-thumb' : 'old-thumb-' + n }),
            h('div', { class: 'chosen-text' },
              h('strong', { text: ctx.oldImages.length > 1 ? 'Image recherchée n° ' + n : 'Image recherchée dans la signature de chacun' }),
              h('span', { class: 'small-text', id: i === 0 ? 'old-certainty' : 'old-certainty-' + n, text: certainty(img.source) }),
              h('button', { type: 'button', class: 'small', id: i === 0 ? 'old-change' : 'old-remove-' + n, text: 'Ne plus la chercher', onclick: () => { ctx.oldImages.splice(i, 1); changed(); } })));
        })));
      }
      if (ctx.oldImages.length < MAX_OLD_IMAGES) {
        const first = !ctx.oldImages.length;
        parts.push(dropZone({
          id: 'old-drop', compact: !first,
          label: first ? 'Déposez l\'image à retirer (par exemple l\'ancien logo)' : 'Ajouter une autre image à retirer',
          hint: first
            ? 'Le fichier d\'origine, tel que chacun l\'a recopié dans sa signature. Plusieurs anciens logos selon l\'époque ? Déposez-les tous, ensemble ou l\'un après l\'autre.'
            : 'Par exemple un logo plus ancien encore. Jusqu\'à ' + MAX_OLD_IMAGES + ' images.',
          onFiles: async (files) => {
            const got = await receiveAll(files, MAX_OLD_IMAGES - ctx.oldImages.length);
            if (!got.length) return;
            const known = new Set(ctx.oldImages.map((o) => o.source));
            ctx.oldImages.push(...got.filter((g) => !known.has(g.source)));
            changed();
          },
        }));
      }
      if (ctx.oldImages.length) {
        parts.push(h('p', { class: 'keep-line', id: 'old-keep' }, icon('ok'), h('span', { text: 'Conservé : le texte de chacun et toutes ses autres images (photo, logo du service…). Seule une image identique à '
          + (ctx.oldImages.length > 1 ? 'l\'une de celles-ci' : 'celle-ci') + ' est retirée.' })));
      }
    }

    parts.push(h('div', { class: 'field' }, h('span', { class: 'field-label', text: 'Et ensuite ?' }),
      h('div', { class: 'uc-choice-row', role: 'radiogroup', 'aria-label': 'Et ensuite ?' },
        choice('img-replace', false, ctx.replace, 'Les retirer seulement', 'img-replace-non', (v) => { ctx.replace = v; changed(); }),
        choice('img-replace', true, ctx.replace, 'Les remplacer par une nouvelle image', 'img-replace-oui', (v) => { ctx.replace = v; changed(); }))));
    if (ctx.replace) parts.push(...newImagesEditor(ctx, { prefix: 'new', redraw: () => { rename(); drawBody(); } }));
    const name = h('input', { type: 'text', id: 'img-name', maxlength: 100, value: ctx.template.name || '' });
    name.addEventListener('input', () => { ctx.template.name = name.value; ctx.nameTouched = true; drawLive(ctx); scheduleBilan(ctx); });
    parts.push(h('div', { class: 'field' }, h('label', { for: 'img-name', text: 'Nom de ce changement' }), name, h('p', { class: 'help', text: 'Pour le retrouver ; il n\'apparaît pas dans la signature.' })));
    box.replaceChildren(...parts);
  };
  drawBody();
  return step('step-image', 1, 'Les images à retirer', box);
}

function stepAudience(ctx) {
  const picker = audiencePicker({
    value: { target: ctx.rule.target, alsoTargets: ctx.rule.alsoTargets, exclusions: ctx.rule.exclusions },
    idPrefix: 'qui',
    onChange: (v) => { ctx.rule.target = v.target; ctx.rule.alsoTargets = v.alsoTargets; ctx.rule.exclusions = v.exclusions; drawLive(ctx); scheduleBilan(ctx); },
  });
  return step('step-qui', 2, 'Qui la reçoit ?', picker,
    h('div', { class: 'audience-live', id: 'qui-live', 'aria-live': 'polite' }));
}

function stepPeriod(ctx) {
  const picker = periodPicker({
    validFrom: ctx.rule.validFrom, validUntil: ctx.rule.validUntil, idPrefix: 'quand',
    onChange: (v) => { ctx.rule.validFrom = v.validFrom; ctx.rule.validUntil = v.validUntil; ctx.periodInvalid = !v.valid; drawLive(ctx); scheduleBilan(ctx); },
  });
  return step('step-quand', 3, 'Quand ?', picker);
}

function stepBilan(ctx) {
  return step('step-bilan', 4, 'Vérifier et envoyer', h('div', { id: 'bilan-body', 'aria-live': 'polite' }), h('div', { class: 'assistant-actions', id: 'assistant-actions' }));
}

// Parties qui suivent la saisie : aperçu, nombre de personnes, bilan, boutons.
function drawLive(ctx) {
  drawPreview(ctx);
  drawAudienceLive(ctx);
  drawBilan(ctx);
  drawActions(ctx);
}

// Exemple « avant » quand toutes les images sont retirées : des logos différents selon l'époque et une icône.
const sample = (body, w, height) => 'data:image/svg+xml,' + encodeURIComponent('<svg xmlns="http://www.w3.org/2000/svg" width="' + w + '" height="' + height + '">' + body + '</svg>');
const SAMPLE_OLD_IMAGES = [
  sample('<rect width="120" height="40" rx="4" fill="#1f5fa8"/><text x="60" y="25" font-family="Arial" font-size="13" fill="#fff" text-anchor="middle">Logo de 2015</text>', 120, 40),
  sample('<circle cx="20" cy="20" r="17" fill="#e0a21b"/><text x="44" y="25" font-family="Arial" font-size="13" fill="#7a4b00">Logo de 2021</text>', 130, 40),
  sample('<rect width="20" height="20" rx="4" fill="#0a66c2"/><text x="10" y="15" font-family="Arial" font-size="12" font-weight="bold" fill="#fff" text-anchor="middle">in</text>', 20, 20),
];

function drawPreview(ctx) {
  const holder = document.getElementById('preview-body');
  if (!holder) return;
  const b = ctx.bilan;
  const parts = [];
  if (ctx.mode === 'image') {
    if (!ctx.removeAll && !ctx.oldImages.length) { holder.replaceChildren(h('p', { class: 'muted', text: 'Choisissez l\'image à retirer : l\'aperçu montrera la signature avant et après.' })); return; }
    const who = b && b.example ? b.example.name : null;
    const before = personalExampleHtml({ name: who, images: ctx.removeAll ? SAMPLE_OLD_IMAGES : ctx.oldImages.slice(0, 4).map((o) => assetUrl(o.source)) });
    const after = personalExampleHtml({ name: who }) + (ctx.replace && b && b.example ? b.example.additionHtml : '');
    parts.push(h('div', { class: 'before-after' },
      h('div', {}, h('h3', { text: 'Avant' }), frame(before)),
      h('div', {}, h('h3', { text: 'Après' }), frame(after))),
      h('p', { class: 'preview-legend' }, icon('info'), h('span', { text: ctx.removeAll
        ? 'Exemple de signature personnelle, avec des logos différents selon l\'époque et une icône : toutes ses images sont retirées, le texte reste. La vraie est sur le PC de chacun.'
        : 'Exemple de signature personnelle : la vraie est sur le PC de chacun. Le PC retire une image seulement s\'il la reconnaît ; le reste est conservé.' })));
  } else {
    if (!ctx.images.length) { holder.replaceChildren(h('p', { class: 'muted', text: 'Choisissez une image : elle apparaîtra ici, sous un exemple de signature.' })); return; }
    const example = b && b.example ? b.example : { baseKind: 'personnelle', additionHtml: imagesHtml(ctx) };
    parts.push(bannerPreview(example));
  }
  const people = b ? (b.recipients || []) : [];
  if (people.length > 1) {
    const select = h('select', { id: 'preview-person', 'aria-label': 'Exemple pour' }, people.slice(0, 200).map((p) => h('option', { value: p.id, text: p.name, selected: (b.example && b.example.personId === p.id) || undefined })));
    select.addEventListener('change', () => { ctx.examplePerson = select.value; scheduleBilan(ctx, 0); });
    parts.unshift(h('div', { class: 'preview-person' }, h('label', { for: 'preview-person', text: 'Exemple pour' }), select));
  }
  holder.replaceChildren(...parts);
}

function frame(html) {
  const doc = '<!doctype html><html><head><meta charset="utf-8"></head><body style="margin:12px;font-family:Arial,sans-serif">'
    + '<p style="color:#555;font-size:13px;margin:0 0 12px">Bonjour,<br><br>Voici les éléments demandés.<br><br>Cordialement,</p>' + showAssets(html) + '</body></html>';
  const f = h('iframe', { class: 'preview-frame', sandbox: 'allow-same-origin', title: 'Aperçu', srcdoc: doc });
  // Signature plus large que l'aperçu (images côte à côte, grande bannière) : réduite pour être vue en entier.
  f.addEventListener('load', () => {
    const d = f.contentDocument && f.contentDocument.documentElement;
    if (!d) return;
    const room = f.clientWidth;
    if (room > 0 && d.scrollWidth > room + 2) f.contentDocument.body.style.zoom = String(Math.max(0.3, room / d.scrollWidth));
    f.style.height = (d.scrollHeight + 8) + 'px';
  });
  return f;
}

// Aperçu immédiat, avant le calcul du serveur : les images seules, dans la disposition choisie.
function imagesHtml(ctx) {
  const row = ctx.layout === 'row' && ctx.images.length > 1;
  return '<div style="height:8px"></div>' + ctx.images.map((img) => {
    const size = sizeOf(ctx, img);
    return '<img src="' + img.source + '" width="' + size.widthPx + '" height="' + size.heightPx + '" alt="" style="' + (row ? 'margin:0 12px 6px 0;vertical-align:middle' : 'display:block;margin:0 0 6px') + '">';
  }).join('');
}

function drawAudienceLive(ctx) {
  const holder = document.getElementById('qui-live');
  if (!holder) return;
  const b = ctx.bilan;
  if (!b) { holder.replaceChildren(ctx.bilanError ? h('p', { class: 'field-error', text: ctx.bilanError }) : h('p', { class: 'muted small-text', text: 'Calcul…' })); return; }
  const list = (title, people, id) => (people.length ? h('details', { class: 'fold people-fold', id },
    h('summary', { text: title }),
    h('ul', { class: 'people-list' }, people.map((p) => h('li', {}, h('a', { href: '#/directory?personne=' + encodeURIComponent(p.id), text: p.name }), h('span', { class: 'muted small-text', text: ' ' + p.email }))))) : null);
  holder.replaceChildren(...[
    h('p', { class: 'audience-count', id: 'qui-count' }, icon('people'), h('strong', { text: plural(b.audience, 'personne la recevra', 'personnes la recevront') }),
      b.reference && b.reference !== todayIso() ? h('span', { class: 'muted small-text', text: ' (au ' + longDayText(b.reference) + ')' }) : null),
    list('Voir les ' + plural(b.audience, 'personne', 'personnes') + (b.audience > b.recipients.length ? ' (les ' + b.recipients.length + ' premières)' : ''), b.recipients || [], 'qui-recipients'),
    list(plural(b.excluded, 'exception', 'exceptions'), b.excludedPeople || [], 'qui-excluded'),
    list(plural(b.withoutSignature, 'compte sans signature (technique) : rien n\'y est ajouté', 'comptes sans signature (techniques) : rien n\'y est ajouté'), b.withoutSignaturePeople || [], 'qui-none')].filter(Boolean));
}

const todayIso = () => { const d = new Date(); return d.getFullYear() + '-' + String(d.getMonth() + 1).padStart(2, '0') + '-' + String(d.getDate()).padStart(2, '0'); };

function bilanSentence(ctx) {
  const b = ctx.bilan;
  const name = (ctx.template.name || '').trim() || (ctx.mode === 'image' ? 'l\'ancienne image' : 'la bannière');
  const when = periodSentence(ctx.rule.validFrom, ctx.rule.validUntil);
  const n = plural(b.audience, 'personne', 'personnes');
  const personalCount = (b.bases || []).filter((x) => x.kind === 'personnelle').reduce((s, x) => s + x.count, 0);
  const orgBases = (b.bases || []).filter((x) => x.kind === 'organisation');
  if (ctx.mode === 'image') {
    const k = ctx.images.length;
    const adds = ctx.replace && k > 0;
    const added = k > 1 ? 'Les ' + k + ' nouvelles images s\'ajouteront' : 'La nouvelle image s\'ajoutera';
    if (!personalCount) {
      return [h('strong', { text: 'Aucune des ' + n + ' ne garde sa propre signature' }), ' : elles reçoivent une signature de l\'organisation, que ce retrait ne modifie pas. '
        + (adds ? added + ' sous leur signature, ' + when + '.' : 'Rien ne changerait pour elles.')];
    }
    const whom = 'de la signature personnelle de ' + plural(personalCount, 'personne', 'personnes');
    const sentence = ctx.removeAll
      ? [h('strong', { text: 'Toutes les images seront retirées ' + whom }), ', ' + when + ' : anciens logos, photo, icônes. Leur texte est conservé.']
      : ctx.oldImages.length > 1
        ? [h('strong', { text: 'Les ' + ctx.oldImages.length + ' anciennes images seront retirées ' + whom }), ', ' + when + ', là où leur PC les reconnaît. Leur texte et leurs autres images sont conservés.']
        : [h('strong', { text: 'L\'ancienne image sera retirée ' + whom }), ', ' + when + ', là où leur PC la reconnaît. Leur texte et leurs autres images sont conservés.'];
    if (adds) sentence.push(' ' + added + ' dessous pour ' + n + '.');
    return sentence;
  }
  const kept = orgBases.length && personalCount ? 'Leur signature est conservée telle quelle (celle de l\'organisation ou la leur).'
    : orgBases.length ? 'Leur signature de l\'organisation est conservée telle quelle.' : 'Leur texte personnel est conservé.';
  const images = ctx.images.length > 1 ? ' (' + ctx.images.length + ' images ' + (ctx.layout === 'row' ? 'côte à côte' : 'l\'une sous l\'autre') + ')' : '';
  return [h('strong', { text: 'La bannière « ' + name + ' »' + images + ' sera ajoutée sous la signature de ' + n }), ', ' + when + '. ' + kept];
}

// Première ligne du bilan : ce qui est retiré, ce qui est ajouté.
function imagesLine(ctx) {
  const k = ctx.images.length;
  const layout = k > 1 ? (ctx.layout === 'row' ? ', côte à côte' : ', l\'une sous l\'autre') : '';
  const links = ctx.images.filter((i) => (i.link || '').trim());
  if (ctx.mode === 'image') {
    const gone = ctx.removeAll ? 'Toutes les images retirées' : ctx.oldImages.length > 1 ? ctx.oldImages.length + ' images précises retirées' : 'Image retirée';
    if (!ctx.replace || !k) return gone + ', rien n\'est ajouté.';
    return gone + ', puis ' + (k > 1 ? k + ' nouvelles images ajoutées dessous' + layout : 'nouvelle image ajoutée dessous') + '.';
  }
  const name = (ctx.template.name || '').trim() || 'bannière';
  if (k <= 1) return 'Image : ' + name + (links.length ? ', lien vers ' + links[0].link.trim() : ', sans lien') + '.';
  return k + ' images' + layout + ' : ' + name + (links.length ? ', ' + plural(links.length, 'lien', 'liens') : ', sans lien') + '.';
}

function drawBilan(ctx) {
  const holder = document.getElementById('bilan-body');
  if (!holder) return;
  const missing = ready(ctx);
  if (missing.length) {
    holder.replaceChildren(h('p', { class: 'muted', text: 'Il reste à compléter :' }), h('ul', { class: 'missing-list', id: 'bilan-missing' }, missing.map((m) => h('li', {}, h('a', { href: '#' + m.step, onclick: (e) => { e.preventDefault(); goTo(m.step); }, text: m.text })))));
    return;
  }
  const b = ctx.bilan;
  if (!b) { holder.replaceChildren(ctx.bilanError ? h('div', { class: 'error-box', role: 'alert', text: ctx.bilanError }) : h('p', { class: 'muted', text: 'Calcul du bilan…' })); return; }
  const fix = (stepId, label) => h('a', { href: '#' + stepId, class: 'bilan-fix', onclick: (e) => { e.preventDefault(); goTo(stepId); }, text: label });
  const items = [];
  const orgBases = (b.bases || []).filter((x) => x.kind === 'organisation');
  const personal = (b.bases || []).find((x) => x.kind === 'personnelle');
  items.push(h('li', {}, h('span', { text: imagesLine(ctx) }), ' ', fix('step-image', ctx.mode === 'image' || ctx.images.length > 1 ? 'Modifier les images' : 'Modifier l\'image')));
  items.push(h('li', {}, h('span', { text: 'Pour : ' + audienceText(ctx.rule) + ' — ' + plural(b.audience, 'personne', 'personnes') + '.' }), ' ', fix('step-qui', 'Modifier le public')));
  items.push(h('li', {}, h('span', { text: 'Quand : ' + periodSentence(ctx.rule.validFrom, ctx.rule.validUntil) + (ctx.rule.validUntil ? ', puis retirée automatiquement.' : '.') }), ' ', fix('step-quand', 'Modifier les dates')));
  if (orgBases.length || personal) {
    const under = [...orgBases.map((x) => plural(x.count, 'personne', 'personnes') + ' sous la signature de l\'organisation « ' + x.name + ' » (inchangée)'), personal ? plural(personal.count, 'personne', 'personnes') + ' sous leur signature personnelle (conservée)' : null].filter(Boolean);
    items.push(h('li', { class: 'muted' }, h('span', { text: 'Sous quelle signature : ' + under.join(' ; ') + '.' })));
  }
  if (ctx.mode === 'image' && orgBases.length) {
    const names = new Set(ctx.oldImages.map((o) => assetName(o.source)));
    const inOrg = ctx.removeAll ? [] : state.templates.filter((t) => t.placement !== 'AppendToPersonal' && (t.assets || []).some((a) => names.has(a)));
    const orgCount = plural(orgBases.reduce((s, x) => s + x.count, 0), 'personne reçoit', 'personnes reçoivent');
    items.push(h('li', { class: inOrg.length ? 'warn' : 'muted' }, h('span', { text: inOrg.length
      ? (names.size > 1 ? 'Une de ces images figure' : 'L\'image figure') + ' aussi dans la signature de l\'organisation « ' + inOrg.map((t) => t.name).join(' », « ') + ' » : remplacez-la directement dans cette signature.'
      : ctx.removeAll
        ? orgCount + ' une signature de l\'organisation : ce retrait ne la modifie pas (changez ses images dans « Signatures et bannières »). Pour qu\'elles gardent la signature écrite dans Outlook, choisissez « Chacun garde sa propre signature » dans Destinataires et périodes.'
        : orgCount + ' une signature de l\'organisation, qui ne contient pas ' + (names.size > 1 ? 'ces images' : 'cette image') + ' : rien à retirer pour elles. Pour qu\'elles gardent la signature écrite dans Outlook, choisissez « Chacun garde sa propre signature » dans Destinataires et périodes.' }),
    inOrg.length ? [' ', h('a', { href: '#/templates/' + encodeURIComponent(inOrg[0].id), text: 'Ouvrir la signature' })] : [' ', h('a', { href: '#/rules', text: 'Destinataires et périodes' })]));
  }
  if (b.excluded) items.push(h('li', { class: 'muted', text: plural(b.excluded, 'exception', 'exceptions') + ' : ' + (b.excludedPeople || []).slice(0, 5).map((p) => p.name).join(', ') + (b.excluded > 5 ? '…' : '') + '.' }));
  if (b.withoutSignature) items.push(h('li', { class: 'muted', text: plural(b.withoutSignature, 'compte technique (sans signature) n\'est pas concerné', 'comptes techniques (sans signature) ne sont pas concernés') + '.' }));
  if (b.disabled) items.push(h('li', { class: 'muted', text: plural(b.disabled, 'fiche désactivée est ignorée', 'fiches désactivées sont ignorées') + '.' }));
  if (b.stacked) items.push(h('li', { class: 'warn', text: plural(b.stacked, 'personne a', 'personnes ont') + ' déjà « ' + (b.stackedWith || []).join(' », « ') + ' » : '
    + (ctx.mode === 'image' ? 'les deux s\'appliqueront ensemble (images retirées par l\'un et l\'autre, images ajoutées l\'une sous l\'autre).' : 'les deux s\'afficheront l\'une sous l\'autre.') }));
  items.push(h('li', { class: 'muted', text: b.postes
    ? 'Ces personnes utilisent ' + plural(b.postes, 'PC équipé connu', 'PC équipés connus') + '. Après l\'envoi, vous suivrez leur confirmation dans « Envois aux PC ».'
    : 'Aucun PC équipé connu pour ces personnes : elles recevront le changement quand leur PC sera équipé.' }));
  const issues = (b.templateIssues || []).filter((i) => String(i.severity).toLowerCase() === 'error');
  holder.replaceChildren(...[
    h('p', { class: 'bilan-sentence', id: 'bilan-sentence' }, ...bilanSentence(ctx)),
    issues.length ? h('div', { class: 'error-box', role: 'alert' }, h('p', { text: 'À corriger : ' + issues.map((i) => i.message).join(' ; ') })) : null,
    h('ul', { class: 'bilan-list', id: 'bilan-list' }, items),
    ctx.mode === 'banniere' && b.example ? h('details', { class: 'fold', id: 'bilan-example' }, h('summary', { text: 'Exemple pour ' + b.example.name }), bannerPreview(b.example)) : null].filter(Boolean));
}

// Zone des actions : messages (résultat, erreur) et boutons créés une fois, puis seulement mis à jour — un bilan
// recalculé en retard ne remplace jamais un bouton qu'on vient de cliquer ni le message « Brouillon enregistré ».
function drawActions(ctx) {
  const holder = document.getElementById('assistant-actions');
  if (!holder) return;
  if (!ctx.ui || !holder.contains(ctx.ui.row)) {
    const messages = h('div', { class: 'assistant-messages', id: 'assistant-messages' });
    const note = h('p', { class: 'muted small-text', id: 'assistant-note' });
    const later = h('button', { type: 'button', id: 'assistant-later' });
    later.addEventListener('click', () => saveAndTell(ctx, { draft: !isLive(ctx) }));
    const send = h('button', { type: 'button', class: 'primary', id: 'assistant-send' });
    send.addEventListener('click', () => saveAndSend(ctx));
    const remove = h('button', { type: 'button', class: 'ghost danger-text', id: 'assistant-delete', text: 'Supprimer ce brouillon', onclick: () => removeDraft(ctx) });
    const row = h('div', { class: 'row assistant-buttons' }, remove, later, send);
    holder.replaceChildren(messages, note, row);
    ctx.ui = { messages, note, later, send, remove, row };
  }
  // Le message « Brouillon enregistré » ne reste pas affiché une fois la saisie de nouveau modifiée.
  if (isDirty(ctx) && ctx.ui.messages.querySelector('#assistant-outcome')) ctx.ui.messages.replaceChildren();
  const live = isLive(ctx);
  const blocked = ready(ctx).length > 0 || !ctx.bilan || ((ctx.bilan.templateIssues || []).some((i) => String(i.severity).toLowerCase() === 'error'));
  const { note, later, send, remove } = ctx.ui;
  note.textContent = live
    ? 'Déjà envoyée aux PC : vos modifications partiront au prochain envoi.'
    : 'Rien ne part aux PC tant que vous ne confirmez pas l\'envoi. « Enregistrer pour plus tard » garde un brouillon que personne n\'enverra par erreur.';
  later.replaceChildren(icon('draft'), h('span', { text: live ? 'Enregistrer (partira au prochain envoi)' : 'Enregistrer pour plus tard' }));
  later.disabled = Boolean(ctx.saving || ready(ctx).some((m) => m.step === 'step-image'));
  send.replaceChildren(icon('send'), h('span', { text: live ? 'Enregistrer et envoyer aux PC' : 'Confirmer l\'envoi aux PC' }));
  send.disabled = Boolean(ctx.saving || blocked);
  remove.hidden = !(ctx.ruleId && (ctx.sent === 'draft' || ctx.rule.draft));
}

const isLive = (ctx) => Boolean(ctx.ruleId && ctx.sent && ctx.sent !== 'draft' && !ctx.rule.draft);

function goTo(stepId) {
  const el = document.getElementById(stepId);
  if (!el) return;
  el.scrollIntoView({ behavior: 'smooth', block: 'start' });
  const focusable = el.querySelector('input:not([type="hidden"]):not([hidden]), select, textarea, [role="button"], button');
  if (focusable) setTimeout(() => focusable.focus({ preventScroll: true }), 300);
}

// ---------- enregistrement et envoi ----------

async function save(ctx, { draft }) {
  if (ctx.saving) return { ok: false, message: 'Enregistrement déjà en cours.' };
  const missing = ready(ctx).filter((m) => m.step === 'step-image');
  if (missing.length) return { ok: false, message: missing[0].text };
  ctx.saving = true;
  drawActions(ctx);
  const template = buildTemplate(ctx);
  const rule = buildRule(ctx, draft);
  const r = await api('POST', '/api/ajouts', { rule, template });
  ctx.saving = false;
  if (!r.ok) { drawActions(ctx); return { ok: false, message: (r.data && r.data.message) || 'Enregistrement impossible : la console ne répond pas.' }; }
  const first = !ctx.ruleId;
  ctx.rule = r.data.rule;
  ctx.template = r.data.template;
  ctx.ruleId = r.data.rule.id;
  ctx.sent = r.data.state;
  ctx.saved = snapshot(ctx);
  if (first) history.replaceState(null, '', '#/' + (ctx.mode === 'image' ? 'image' : 'banniere') + '/' + encodeURIComponent(ctx.ruleId));
  await refreshStatus();
  drawActions(ctx);
  return { ok: true };
}

async function saveAndTell(ctx, { draft }) {
  const result = await save(ctx, { draft });
  if (!result.ok) { showError(ctx, result.message); return; }
  const what = ctx.mode === 'image' ? 'Le retrait d\'image' : 'La bannière « ' + ctx.template.name + ' »';
  showOutcome(ctx, draft
    ? { title: 'Brouillon enregistré', text: what + ' est gardé' + (ctx.mode === 'image' ? '' : 'e') + ' pour plus tard : rien n\'a été envoyé aux PC. Vous le retrouverez sur l\'accueil, rubrique « En cours », et dans « Destinataires et périodes ».' }
    : { title: 'Enregistré', text: what + ' partira au prochain envoi aux PC. Rien n\'est envoyé tant que vous ne cliquez pas sur « Envoyer aux PC ».', send: true });
}

async function saveAndSend(ctx) {
  const wasDraft = !ctx.ruleId || ctx.sent === 'draft' || ctx.rule.draft;
  // Un brouillon reste un brouillon tant que l'envoi n'est pas confirmé : annuler le bilan ne l'envoie pas.
  const result = await save(ctx, { draft: wasDraft });
  if (!result.ok) { showError(ctx, result.message); return; }
  const published = await publishNow({
    ready: wasDraft ? [ctx.ruleId] : [],
    highlight: { rules: [ctx.ruleId], templates: [ctx.template.id] },
    title: (ctx.mode === 'image' ? 'Envoyer le retrait d\'image aux PC' : 'Envoyer la bannière « ' + ctx.template.name + ' » aux PC'),
  });
  if (!published) {
    showOutcome(ctx, { title: 'Envoi non confirmé', text: wasDraft ? 'Rien n\'a été envoyé : votre travail est gardé en brouillon. Vous pourrez l\'envoyer plus tard depuis l\'accueil (« En cours »).' : 'Rien n\'a été envoyé : vos modifications sont enregistrées et partiront au prochain envoi aux PC.', quiet: true });
  }
}

async function removeDraft(ctx) {
  const ok = await confirmDialog({ title: 'Supprimer ce brouillon ?', message: ['Il n\'a jamais été envoyé aux PC : rien ne change pour personne.'], confirmLabel: 'Supprimer', danger: true });
  if (!ok) return;
  const r = await api('DELETE', '/api/ajouts/' + encodeURIComponent(ctx.ruleId));
  if (!r.ok) { showError(ctx, (r.data && r.data.message) || 'Suppression impossible.'); return; }
  ctx.saved = snapshot(ctx);
  notify('Brouillon supprimé.', { kind: 'success' });
  location.hash = '#/home';
}

function showError(ctx, message) {
  drawActions(ctx);
  if (!ctx.ui) return;
  const box = h('div', { class: 'error-box', role: 'alert', id: 'assistant-error' }, h('p', { text: message + ' Votre saisie est conservée : corrigez si besoin, puis réessayez.' }));
  ctx.ui.messages.replaceChildren(box);
  box.scrollIntoView({ block: 'center' });
}

function showOutcome(ctx, { title, text, send, quiet }) {
  drawActions(ctx);
  if (!ctx.ui) return;
  const box = h('div', { class: quiet ? 'notice-box' : 'success-box', role: 'status', id: 'assistant-outcome', tabindex: '-1' },
    h('p', {}, h('strong', { text: title + '. ' }), text),
    h('div', { class: 'row' },
      h('a', { class: 'btn-link', href: '#/home', text: 'Retour à l\'accueil' }),
      h('a', { class: 'btn-link', href: '#/campagne/' + encodeURIComponent(ctx.ruleId), text: 'Voir la fiche' }),
      send ? h('button', { type: 'button', class: 'primary small', text: 'Envoyer aux PC', onclick: () => publishNow({ highlight: { rules: [ctx.ruleId], templates: [ctx.template.id] } }) }) : null));
  ctx.ui.messages.replaceChildren(box);
  box.focus();
  // Le titre et l'état suivent l'enregistrement.
  const titleEl = document.getElementById('assistant-title');
  if (titleEl) titleEl.replaceChildren(h('span', { text: ctx.template.name || 'Bannière' }), ' ', stateBadge(ruleState(ctx.rule, ctx.sent)));
}
