// Assistants « Ajouter une bannière » (#/banniere) et « Retirer ou remplacer une image » (#/image), reprise d'un
// brouillon ou modification d'une campagne (#/banniere/<id>, #/image/<id>). Un parcours continu, sur une page :
// 1. l'image, aussitôt montrée sous un exemple de signature ; 2. qui la reçoit ; 3. quand ; 4. bilan en français courant,
// calculé sur les données réelles, d'où l'on corrige chaque point ; puis « Enregistrer pour plus tard » ou « Confirmer
// l'envoi aux PC ». La bannière et sa règle sont enregistrées ensemble (POST /api/ajouts) ; un brouillon ne part jamais
// tant que l'envoi ne le nomme pas (publishNow({ ready })).
import {
  state, h, api, icon, notify, setLeaveGuard, publishNow, refreshStatus, uploadImage, fitImage, unavailable, showAssets,
  confirmDialog,
} from './core.js';
import {
  audiencePicker, periodPicker, bannerPreview, personalExampleHtml, periodSentence, plural, stateBadge, ruleState,
  stampText, audienceText, longDayText,
} from './ui-commun.js';

export function renderBanniere(main, detail, params) { return renderAssistant(main, detail, 'banniere', params); }
export function renderImage(main, detail, params) { return renderAssistant(main, detail, 'image', params); }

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

// params « modele » : bannière déjà dans le catalogue, à donner à des destinataires (« Choisir les destinataires »).
async function renderAssistant(main, detail, mode, params) {
  const ctx = {
    mode, main, ruleId: detail || null, rule: newRule(), template: newTemplate(), stamp: null, sent: null,
    image: null, oldImage: null, replace: false, link: '', altText: '', width: null, bilan: null, bilanError: null,
    examplePerson: null, saving: false, sharedWith: [],
  };

  if (ctx.ruleId) {
    const r = await api('GET', '/api/ajouts/' + encodeURIComponent(ctx.ruleId));
    if (!r.ok) {
      main.replaceChildren(unavailable({ title: 'Introuvable', text: (r.data && r.data.message) || 'cette bannière n\'existe plus.', onRetry: () => renderAssistant(main, detail, mode) }));
      return;
    }
    ctx.rule = r.data.rule;
    ctx.template = r.data.template || newTemplate();
    ctx.stamp = r.data.stamp;
    ctx.sent = r.data.state;
    ctx.sharedWith = r.data.sharedWith || [];
    const blocks = ctx.template.blocks || [];
    const removal = !blocks.some((b) => b.type === 'image' || b.type === 'banner') && (ctx.template.removeImages || []).length > 0;
    if (mode === 'banniere' && removal) { location.replace('#/image/' + encodeURIComponent(ctx.ruleId)); return; }
    const img = blocks.find((b) => b.type === 'image' || b.type === 'banner');
    if (img) {
      ctx.image = { source: img.source, width: img.widthPx, height: img.heightPx };
      ctx.link = img.linkUrl || '';
      ctx.altText = img.altText || '';
      ctx.width = img.widthPx;
    }
    ctx.original = { blocks, source: img ? img.source : null, link: ctx.link, alt: ctx.altText, width: ctx.width };
    if (mode === 'image') {
      const old = (ctx.template.removeImages || [])[0];
      ctx.oldImage = old ? { source: 'asset:' + old } : null;
      ctx.replace = Boolean(img);
    }
  } else if (params && params.get('modele')) {
    const r = await api('GET', '/api/templates/' + encodeURIComponent(params.get('modele')));
    if (r.ok && r.data) {
      ctx.template = { ...r.data, placement: 'AppendToPersonal' };
      const img = (r.data.blocks || []).find((b) => b.type === 'image' || b.type === 'banner');
      if (img) {
        ctx.image = { source: img.source, width: img.widthPx, height: img.heightPx };
        ctx.link = img.linkUrl || '';
        ctx.altText = img.altText || '';
        ctx.width = img.widthPx;
      }
      // Bannière mise en page dans l'éditeur (texte, plusieurs images…) : gardée telle quelle tant que l'image n'est pas changée ici.
      ctx.original = { blocks: r.data.blocks || [], source: img ? img.source : null, link: ctx.link, alt: ctx.altText, width: ctx.width };
      if (mode === 'image') {
        const old = (r.data.removeImages || [])[0];
        ctx.oldImage = old ? { source: 'asset:' + old } : null;
        ctx.replace = Boolean(img);
      }
    }
  } else if (mode === 'image') {
    ctx.template.name = 'Retrait de l\'ancien logo';
  }

  ctx.saved = snapshot(ctx);
  setLeaveGuard(() => (isDirty(ctx) ? (mode === 'image' ? 'Le retrait d\'image n\'est pas enregistré.' : 'La bannière n\'est pas enregistrée.') : null),
    { save: async () => save(ctx, { draft: ctx.sent === null || ctx.sent === 'draft' || ctx.rule.draft }) });
  draw(ctx);
  scheduleBilan(ctx, 0);
}

// ---------- état ----------

function buildTemplate(ctx) {
  const t = JSON.parse(JSON.stringify(ctx.template));
  t.placement = 'AppendToPersonal';
  t.name = (t.name || '').trim();
  const blocks = [];
  if (ctx.image && (ctx.mode === 'banniere' || ctx.replace)) {
    const size = ctx.width ? { widthPx: ctx.width, heightPx: Math.max(1, Math.round(ctx.image.height * (ctx.width / ctx.image.width))) } : fitImage(ctx.image.width, ctx.image.height, 600, 400);
    blocks.push({ type: 'spacer', heightPx: 8 });
    blocks.push({ type: 'image', source: ctx.image.source, altText: (ctx.altText || t.name || 'Bannière').trim(), widthPx: Math.min(600, size.widthPx), heightPx: Math.min(400, size.heightPx), linkUrl: ctx.link.trim() || null });
  }
  const o = ctx.original;
  t.blocks = o && ctx.image && o.source === ctx.image.source && o.link === ctx.link && o.alt === ctx.altText && o.width === ctx.width ? o.blocks : blocks;
  t.removeImages = ctx.mode === 'image' && ctx.oldImage ? [assetName(ctx.oldImage.source)] : (ctx.mode === 'banniere' ? (t.removeImages || []) : []);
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
  if (ctx.mode === 'banniere' && !ctx.image) missing.push({ step: 'step-image', text: 'Choisissez l\'image de la bannière.' });
  if (ctx.mode === 'image' && !ctx.oldImage) missing.push({ step: 'step-image', text: 'Choisissez l\'image à retirer.' });
  if (ctx.mode === 'image' && ctx.replace && !ctx.image) missing.push({ step: 'step-image', text: 'Choisissez la nouvelle image, ou « La retirer seulement ».' });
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
  const hasContent = ctx.mode === 'banniere' ? Boolean(ctx.image) : Boolean(ctx.oldImage);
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
        ? 'L\'ancienne image est retirée de la signature de chacun ; le texte et les autres images sont conservés.'
        : 'Une image ajoutée sous la signature de chacun : rien d\'autre n\'est modifié.' }),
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

// Dépôt d'image : clic, clavier ou glisser-déposer.
function dropZone({ id, label, hint, onFile }) {
  const input = h('input', { type: 'file', accept: 'image/png,image/jpeg,image/gif', hidden: true, id: id + '-file' });
  const zone = h('div', { class: 'dropzone', id, role: 'button', tabindex: '0', 'aria-describedby': id + '-hint' },
    icon('image'), h('strong', { text: label }), h('span', { class: 'muted small-text', id: id + '-hint', text: hint }));
  const pick = () => input.click();
  zone.addEventListener('click', pick);
  zone.addEventListener('keydown', (e) => { if (e.key === 'Enter' || e.key === ' ') { e.preventDefault(); pick(); } });
  zone.addEventListener('dragover', (e) => { e.preventDefault(); zone.classList.add('over'); });
  zone.addEventListener('dragleave', () => zone.classList.remove('over'));
  zone.addEventListener('drop', (e) => { e.preventDefault(); zone.classList.remove('over'); const f = e.dataTransfer && e.dataTransfer.files[0]; if (f) onFile(f); });
  input.addEventListener('change', () => { const f = input.files[0]; input.value = ''; if (f) onFile(f); });
  return h('div', {}, zone, input);
}

async function receive(file) {
  const result = await uploadImage(file);
  return result ? { source: result.source, width: result.width, height: result.height, fileName: file.name } : null;
}

function stepBanner(ctx) {
  const box = h('div', { class: 'step-body' });
  const drawBody = () => {
    if (!ctx.image) {
      box.replaceChildren(dropZone({
        id: 'ban-drop', label: 'Déposez l\'image ici, ou cliquez pour la choisir', hint: 'PNG, JPG ou GIF, 1 Mo au plus. Elle s\'affichera sous la signature de chacun.',
        onFile: async (f) => {
          const img = await receive(f);
          if (!img) return;
          ctx.image = img;
          if (!(ctx.template.name || '').trim()) ctx.template.name = niceName(f.name);
          drawBody(); drawLive(ctx); scheduleBilan(ctx, 0);
          const name = document.getElementById('ban-name'); if (name) name.focus();
        },
      }));
      return;
    }
    const name = h('input', { type: 'text', id: 'ban-name', maxlength: 100, value: ctx.template.name || '', required: true, placeholder: 'Par exemple : Noël 2026' });
    name.addEventListener('input', () => { ctx.template.name = name.value; drawLive(ctx); scheduleBilan(ctx); });
    const link = h('input', { type: 'url', id: 'ban-link', maxlength: 300, value: ctx.link, placeholder: 'https://…' });
    link.addEventListener('input', () => { ctx.link = link.value; scheduleBilan(ctx); });
    const width = h('input', { type: 'number', id: 'ban-width', min: 50, max: 600, step: 10, value: ctx.width || fitImage(ctx.image.width, ctx.image.height, 600, 400).widthPx });
    width.addEventListener('change', () => { const v = Number(width.value); ctx.width = v >= 50 && v <= 600 ? v : null; scheduleBilan(ctx); });
    const alt = h('input', { type: 'text', id: 'ban-alt', maxlength: 200, value: ctx.altText, placeholder: 'Par défaut : le nom de la bannière' });
    alt.addEventListener('input', () => { ctx.altText = alt.value; scheduleBilan(ctx); });
    box.replaceChildren(
      h('div', { class: 'chosen-image' },
        h('img', { src: assetUrl(ctx.image.source), alt: 'Image choisie', class: 'chosen-thumb' }),
        h('div', { class: 'chosen-text' }, h('strong', { text: 'Image choisie' }), h('span', { class: 'muted small-text', text: ctx.image.width + ' × ' + ctx.image.height + ' pixels' }),
          h('button', { type: 'button', class: 'small', id: 'ban-change', text: 'Changer d\'image', onclick: () => { ctx.image = null; ctx.width = null; drawBody(); drawLive(ctx); } }))),
      h('div', { class: 'field' }, h('label', { for: 'ban-name', text: 'Nom de la bannière' }), name, h('p', { class: 'help', text: 'Pour la retrouver ; il n\'apparaît pas dans la signature.' })),
      h('div', { class: 'field' }, h('label', { for: 'ban-link' }, 'Lien ouvert au clic ', h('span', { class: 'muted', text: '(facultatif)' })), link),
      h('details', { class: 'fold', id: 'ban-more' }, h('summary', { text: 'Plus d\'options : taille, texte de remplacement' }),
        h('div', { class: 'field' }, h('label', { for: 'ban-width', text: 'Largeur affichée (pixels, 600 au plus)' }), width),
        h('div', { class: 'field' }, h('label', { for: 'ban-alt', text: 'Texte affiché si l\'image est bloquée' }), alt)));
  };
  drawBody();
  return step('step-image', 1, 'Votre bannière', box);
}

function stepImageRemoval(ctx) {
  const box = h('div', { class: 'step-body' });
  const certainty = (source) => (extension(source).toLowerCase() === 'png'
    ? 'Image PNG : reconnue même si Outlook l\'a réenregistrée ou redimensionnée (le PC compare son aspect).'
    : 'Image ' + extension(source).toUpperCase() + ' : reconnue seulement si chacun a recopié exactement ce fichier. Une copie réenregistrée ne sera pas reconnue : elle restera en place.');
  const drawBody = () => {
    const parts = [];
    if (!ctx.oldImage) {
      parts.push(dropZone({
        id: 'old-drop', label: 'Déposez l\'image à retirer (par exemple l\'ancien logo)', hint: 'Le fichier d\'origine, tel que chacun l\'a recopié dans sa signature.',
        onFile: async (f) => { const img = await receive(f); if (!img) return; ctx.oldImage = img; if (!(ctx.template.name || '').trim() || ctx.template.name === 'Retrait de l\'ancien logo') ctx.template.name = 'Retrait de « ' + niceName(f.name) + ' »'; drawBody(); drawLive(ctx); scheduleBilan(ctx, 0); },
      }));
    } else {
      parts.push(h('div', { class: 'chosen-image old' },
        h('img', { src: assetUrl(ctx.oldImage.source), alt: 'Image recherchée', class: 'chosen-thumb', id: 'old-thumb' }),
        h('div', { class: 'chosen-text' }, h('strong', { text: 'Image recherchée dans la signature de chacun' }),
          h('span', { class: 'small-text', id: 'old-certainty', text: certainty(ctx.oldImage.source) }),
          h('button', { type: 'button', class: 'small', id: 'old-change', text: 'Changer d\'image', onclick: () => { ctx.oldImage = null; drawBody(); drawLive(ctx); } }))));
      parts.push(h('p', { class: 'keep-line', id: 'old-keep' }, icon('ok'), h('span', { text: 'Conservé : le texte de chacun et toutes ses autres images (photo, logo du service…). Seule une image identique à celle-ci est retirée.' })));
    }
    const radio = (value, label) => h('label', { class: 'uc-choice' + (ctx.replace === value ? ' selected' : '') },
      h('input', { type: 'radio', name: 'img-replace', id: 'img-replace-' + (value ? 'oui' : 'non'), checked: ctx.replace === value, onchange: () => { ctx.replace = value; drawBody(); drawLive(ctx); scheduleBilan(ctx, 0); } }),
      h('span', { text: label }));
    parts.push(h('div', { class: 'field' }, h('span', { class: 'field-label', text: 'Et ensuite ?' }),
      h('div', { class: 'uc-choice-row', role: 'radiogroup', 'aria-label': 'Et ensuite ?' }, radio(false, 'La retirer seulement'), radio(true, 'La remplacer par une nouvelle image'))));
    if (ctx.replace) {
      if (!ctx.image) {
        parts.push(dropZone({ id: 'new-drop', label: 'Déposez la nouvelle image', hint: 'Elle s\'ajoutera sous la signature de chacun.', onFile: async (f) => { const img = await receive(f); if (!img) return; ctx.image = img; drawBody(); drawLive(ctx); scheduleBilan(ctx, 0); } }));
      } else {
        parts.push(h('div', { class: 'chosen-image' },
          h('img', { src: assetUrl(ctx.image.source), alt: 'Nouvelle image', class: 'chosen-thumb', id: 'new-thumb' }),
          h('div', { class: 'chosen-text' }, h('strong', { text: 'Nouvelle image' }), h('span', { class: 'muted small-text', text: 'Ajoutée sous la signature de chacun (pas à l\'emplacement exact de l\'ancienne).' }),
            h('button', { type: 'button', class: 'small', text: 'Changer d\'image', onclick: () => { ctx.image = null; drawBody(); drawLive(ctx); } }))));
      }
    }
    const name = h('input', { type: 'text', id: 'img-name', maxlength: 100, value: ctx.template.name || '' });
    name.addEventListener('input', () => { ctx.template.name = name.value; drawLive(ctx); scheduleBilan(ctx); });
    parts.push(h('div', { class: 'field' }, h('label', { for: 'img-name', text: 'Nom de ce changement' }), name, h('p', { class: 'help', text: 'Pour le retrouver ; il n\'apparaît pas dans la signature.' })));
    box.replaceChildren(...parts);
  };
  drawBody();
  return step('step-image', 1, 'L\'image à retirer', box);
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

function drawPreview(ctx) {
  const holder = document.getElementById('preview-body');
  if (!holder) return;
  const b = ctx.bilan;
  const parts = [];
  if (ctx.mode === 'image') {
    if (!ctx.oldImage) { holder.replaceChildren(h('p', { class: 'muted', text: 'Choisissez l\'image à retirer : l\'aperçu montrera la signature avant et après.' })); return; }
    const before = personalExampleHtml({ name: b && b.example ? b.example.name : null, imageSrc: assetUrl(ctx.oldImage.source) });
    const after = personalExampleHtml({ name: b && b.example ? b.example.name : null }) + (ctx.replace && b && b.example ? b.example.additionHtml : '');
    parts.push(h('div', { class: 'before-after' },
      h('div', {}, h('h3', { text: 'Avant' }), frame(before)),
      h('div', {}, h('h3', { text: 'Après' }), frame(after))),
      h('p', { class: 'preview-legend' }, icon('info'), h('span', { text: 'Exemple de signature personnelle : la vraie est sur le PC de chacun. Le PC retire l\'image seulement s\'il la reconnaît ; le reste est conservé.' })));
  } else {
    if (!ctx.image) { holder.replaceChildren(h('p', { class: 'muted', text: 'Choisissez une image : elle apparaîtra ici, sous un exemple de signature.' })); return; }
    const example = b && b.example ? b.example : { baseKind: 'personnelle', additionHtml: imageHtml(ctx) };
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
  f.addEventListener('load', () => { const d = f.contentDocument && f.contentDocument.documentElement; if (d) f.style.height = (d.scrollHeight + 8) + 'px'; });
  return f;
}

// Aperçu immédiat, avant le calcul du serveur : l'image seule.
function imageHtml(ctx) {
  const size = ctx.width ? { widthPx: ctx.width, heightPx: Math.round(ctx.image.height * (ctx.width / ctx.image.width)) } : fitImage(ctx.image.width, ctx.image.height, 600, 400);
  return '<div style="height:8px"></div><img src="' + ctx.image.source + '" width="' + size.widthPx + '" height="' + size.heightPx + '" alt="">';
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
    if (!personalCount) {
      return [h('strong', { text: 'Aucune des ' + n + ' ne garde sa propre signature' }), ' : elles reçoivent une signature de l\'organisation, que ce retrait ne modifie pas. '
        + (ctx.replace && ctx.image ? 'La nouvelle image s\'ajoutera sous leur signature, ' + when + '.' : 'Rien ne changerait pour elles.')];
    }
    const sentence = [h('strong', { text: 'L\'ancienne image sera retirée de la signature personnelle de ' + plural(personalCount, 'personne', 'personnes') }), ', ' + when + ', là où leur PC la reconnaît. Leur texte et leurs autres images sont conservés.'];
    if (ctx.replace && ctx.image) sentence.push(' La nouvelle image s\'ajoutera dessous pour ' + n + '.');
    return sentence;
  }
  const kept = orgBases.length && personalCount ? 'Leur signature est conservée telle quelle (celle de l\'organisation ou la leur).'
    : orgBases.length ? 'Leur signature de l\'organisation est conservée telle quelle.' : 'Leur texte personnel est conservé.';
  return [h('strong', { text: 'La bannière « ' + name + ' » sera ajoutée sous la signature de ' + n }), ', ' + when + '. ' + kept];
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
  items.push(h('li', {}, h('span', { text: ctx.mode === 'image' ? (ctx.replace ? 'Image retirée, puis nouvelle image ajoutée dessous.' : 'Image retirée, rien n\'est ajouté.') : 'Image : ' + ((ctx.template.name || '').trim() || 'bannière') + (ctx.link.trim() ? ', lien vers ' + ctx.link.trim() : ', sans lien') + '.' }), ' ', fix('step-image', 'Modifier l\'image')));
  items.push(h('li', {}, h('span', { text: 'Pour : ' + audienceText(ctx.rule) + ' — ' + plural(b.audience, 'personne', 'personnes') + '.' }), ' ', fix('step-qui', 'Modifier le public')));
  items.push(h('li', {}, h('span', { text: 'Quand : ' + periodSentence(ctx.rule.validFrom, ctx.rule.validUntil) + (ctx.rule.validUntil ? ', puis retirée automatiquement.' : '.') }), ' ', fix('step-quand', 'Modifier les dates')));
  if (orgBases.length || personal) {
    const under = [...orgBases.map((x) => plural(x.count, 'personne', 'personnes') + ' sous la signature de l\'organisation « ' + x.name + ' » (inchangée)'), personal ? plural(personal.count, 'personne', 'personnes') + ' sous leur signature personnelle (conservée)' : null].filter(Boolean);
    items.push(h('li', { class: 'muted' }, h('span', { text: 'Sous quelle signature : ' + under.join(' ; ') + '.' })));
  }
  if (ctx.mode === 'image' && orgBases.length) {
    const inOrg = state.templates.filter((t) => t.placement !== 'AppendToPersonal' && (t.assets || []).includes(assetName(ctx.oldImage.source)));
    items.push(h('li', { class: inOrg.length ? 'warn' : 'muted' }, h('span', { text: inOrg.length
      ? 'L\'image figure aussi dans la signature de l\'organisation « ' + inOrg.map((t) => t.name).join(' », « ') + ' » : remplacez-la directement dans cette signature.'
      : plural(orgBases.reduce((s, x) => s + x.count, 0), 'personne reçoit', 'personnes reçoivent') + ' une signature de l\'organisation, qui ne contient pas cette image : rien à retirer pour elles. Pour qu\'elles gardent la signature écrite dans Outlook, choisissez « Chacun garde sa propre signature » dans Destinataires et périodes.' }),
    inOrg.length ? [' ', h('a', { href: '#/templates/' + encodeURIComponent(inOrg[0].id), text: 'Ouvrir la signature' })] : [' ', h('a', { href: '#/rules', text: 'Destinataires et périodes' })]));
  }
  if (b.excluded) items.push(h('li', { class: 'muted', text: plural(b.excluded, 'exception', 'exceptions') + ' : ' + (b.excludedPeople || []).slice(0, 5).map((p) => p.name).join(', ') + (b.excluded > 5 ? '…' : '') + '.' }));
  if (b.withoutSignature) items.push(h('li', { class: 'muted', text: plural(b.withoutSignature, 'compte technique (sans signature) n\'est pas concerné', 'comptes techniques (sans signature) ne sont pas concernés') + '.' }));
  if (b.disabled) items.push(h('li', { class: 'muted', text: plural(b.disabled, 'fiche désactivée est ignorée', 'fiches désactivées sont ignorées') + '.' }));
  if (b.stacked) items.push(h('li', { class: 'warn', text: plural(b.stacked, 'personne a', 'personnes ont') + ' déjà « ' + (b.stackedWith || []).join(' », « ') + ' » : les deux s\'afficheront l\'une sous l\'autre.' }));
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
