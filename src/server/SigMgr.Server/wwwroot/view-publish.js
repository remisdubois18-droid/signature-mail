// Envoi aux PC : saisie en cours enregistrée d'abord, bilan (ce qui part, ce que la diffusion comprend aussi, adresse par
// adresse, brouillons gardés pour plus tard), confirmation explicite, puis suivi de l'envoi. Le bilan est calculé par la
// console sur ce qui est ENREGISTRÉ ; un jeton garantit que ce qui part est exactement ce qui a été vérifié (sinon le bilan
// est actualisé). Les brouillons ne partent jamais, sauf ceux que l'envoi nomme (« ready ») : l'envoi les marque prêts.
import {
  h, api, icon, notify, alertDialog, choiceDialog, pendingEdits, saveCurrentEdits, refreshStatus, issuesList,
  frDateTime, previewFrame, rememberReturn, helpTip, momentText,
} from './core.js';
import { stampText, plural as count } from './ui-commun.js';

const PART_NAMES = { templates: 'signatures et bannières', rules: 'destinataires et périodes', directory: 'personnes', settings: 'réglages' };
const KIND = { Added: 'nouveau', Removed: 'supprimé', Modified: 'modifié' };
const plural = (n, one, many) => n + ' ' + (n > 1 ? many : one);
const STEP = 50;

let busy = false;

// Point d'entrée du bouton « Envoyer aux PC » (en-tête, accueil, assistants).
// focus : section à ouvrir d'emblée (« review-losing », « review-changed », « review-gaining »).
// ready : brouillons que cet envoi doit marquer prêts et envoyer (« Confirmer l'envoi aux PC » d'un assistant).
// highlight : { rules: [...], templates: [...] } — ce que la personne vient de préparer ; le reste est « aussi » envoyé.
export async function publishFlow({ focus, ready, highlight, title } = {}) {
  if (busy) return null;
  busy = true;
  try {
    if (!(await settlePendingEdits('envoyer aux PC'))) return null;
    return await openReview({ allowPublish: true, focus, ready: ready || [], highlight: highlight || null, title });
  } finally {
    busy = false;
  }
}

// « Vérifier les changements » (tableau de bord) : même revue, avec le bouton de publication.
export async function reviewFlow() {
  return publishFlow();
}

// Saisie non enregistrée sur l'écran courant : proposer de l'enregistrer d'abord. Vrai si l'on peut continuer.
async function settlePendingEdits(goal) {
  const pending = pendingEdits();
  if (!pending) return true;
  const choice = await choiceDialog({
    title: 'Enregistrer avant de ' + goal + ' ?',
    message: [pending, 'Seul ce qui est enregistré peut partir aux PC. Enregistrez d\'abord : le bilan sera calculé sur ce que vous venez d\'enregistrer.'],
    choices: [{ value: 'back', label: 'Revenir à ma saisie' }, { value: 'save', label: 'Enregistrer et vérifier', kind: 'primary' }],
  });
  if (choice !== 'save') return false;
  const saved = await saveCurrentEdits();
  if (!saved.ok) {
    await alertDialog({
      title: 'Enregistrement impossible',
      message: [saved.message, 'Votre saisie est toujours à l\'écran : corrigez-la, puis cliquez de nouveau sur « Envoyer aux PC ». Rien n\'a été envoyé.'],
      closeLabel: 'Revenir à ma saisie',
    });
    return false;
  }
  await refreshStatus();
  notify('Modifications enregistrées. Voici leur impact.', { kind: 'success' });
  return true;
}

// ---------- revue d'impact ----------

async function loadReview(ready = []) {
  const r = await api('GET', '/api/publications/review' + (ready.length ? '?pret=' + encodeURIComponent(ready.join(',')) : ''));
  return r.ok ? r.data : null;
}

async function openReview({ allowPublish, focus, ready = [], highlight = null, title }) {
  let review = await loadReview(ready);
  if (!review) {
    notify('Bilan indisponible : la console ne répond pas. Réessayez dans un instant.', { kind: 'error' });
    return null;
  }
  const titleId = 'review-title';
  const notice = h('div', { class: 'review-notice', role: 'status', 'aria-live': 'polite' });
  const body = h('div', { class: 'dialog-body review-body' });
  const publishButton = h('button', { type: 'button', class: 'primary', id: 'review-publish' });
  const cancel = h('button', { type: 'button', text: 'Annuler', onclick: () => dialog.close('') });
  const dialog = h('dialog', { class: 'dialog dialog-wide review-dialog', 'aria-labelledby': titleId },
    h('div', { class: 'dialog-head' }, h('h2', { id: titleId })),
    notice, body,
    h('div', { class: 'dialog-actions' }, cancel, allowPublish ? publishButton : null));
  const opener = document.activeElement;
  document.body.append(dialog);

  const draw = () => {
    dialog.querySelector('h2').textContent = title || (review.lastPublishedVersion ? 'Vérifier avant d\'envoyer aux PC' : 'Vérifier avant le premier envoi aux PC');
    const content = reviewContent(review, highlight);
    body.replaceChildren(...content.parts);
    publishButton.replaceChildren(icon('send'), h('span', { text: content.alsoCount > 0 ? 'Envoyer tous les changements listés' : 'Envoyer aux PC' }));
    publishButton.disabled = !review.canPublish;
    publishButton.title = review.canPublish ? '' : 'Corrigez d\'abord les erreurs indiquées.';
  };
  draw();

  let published = null;
  publishButton.addEventListener('click', async () => {
    publishButton.disabled = true;
    cancel.disabled = true;
    notice.replaceChildren(h('p', { class: 'muted', text: 'Envoi en cours…' }));
    const r = await api('POST', '/api/publish', { reviewToken: review.token, ready: review.ready || [] });
    cancel.disabled = false;
    if (r.ok) {
      published = r.data;
      dialog.close('ok');
      return;
    }
    if (r.status === 409) {
      const fresh = await loadReview(ready);
      if (fresh) review = fresh;
      draw();
      notice.replaceChildren(h('div', { class: 'warning-box' }, icon('alert'),
        h('p', { text: 'Le contenu à envoyer a changé depuis votre vérification (un collègue a enregistré ou envoyé quelque chose) : le bilan ci-dessous a été actualisé. Relisez-le, puis confirmez.' })));
      notice.focus();
      return;
    }
    const fresh = await loadReview(ready);
    if (fresh) review = fresh;
    draw();
    notice.replaceChildren(h('div', { class: 'error-box', role: 'alert' }, h('p', { text: 'Envoi impossible : ' + ((r.data && r.data.message) || 'erreur de la console') + '. Rien n\'a été envoyé aux PC.' }),
      r.data && r.data.issues ? issuesList(r.data.issues) : null));
  });

  dialog.addEventListener('cancel', () => { dialog.returnValue = ''; });
  dialog.showModal();
  const target = focus && document.getElementById(focus);
  if (target) { target.open = true; target.scrollIntoView({ block: 'start' }); target.querySelector('summary').focus(); } else (allowPublish && review.canPublish ? publishButton : cancel).focus();
  await new Promise((resolve) => dialog.addEventListener('close', resolve));
  dialog.remove();
  if (published) {
    await refreshStatus();
    notify('Envoyé aux PC. Vous suivez maintenant leur confirmation.', { kind: 'success' });
    location.hash = '#/publications/' + published.version;
    return published;
  }
  if (opener && opener.isConnected && typeof opener.focus === 'function') opener.focus();
  return null;
}

// Contenu du bilan : ce qui part (ce que la personne vient de préparer d'abord, puis « cette diffusion comprend aussi »),
// impact adresse par adresse, brouillons gardés pour plus tard. Renvoie { parts, alsoCount }.
function reviewContent(review, highlight) {
  const parts = [];
  if (!review.canPublish) {
    parts.push(h('div', { class: 'error-box', role: 'alert' },
      h('p', {}, h('strong', { text: 'Envoi impossible pour l\'instant.' }), ' Corrigez ces points (rien n\'est envoyé aux PC) :'),
      issuesList((review.issues || []).filter((i) => String(i.severity).toLowerCase() === 'error'))));
    return { parts, alsoCount: 0 };
  }

  const a = review.addresses;
  const items = changeItems(review);
  const mine = (it) => highlight
    ? ((it.group === 'rules' && (highlight.rules || []).includes(it.id)) || (it.group === 'templates' && (highlight.templates || []).includes(it.id)))
    : !(it.stamp && it.stamp.byId && review.currentUserId && it.stamp.byId !== review.currentUserId);
  const first = items.filter(mine);
  const also = items.filter((it) => !mine(it));

  if (review.lastPublishedVersion && !items.length && a && a.changedCount + a.gainingCount + a.losingCount === 0) {
    parts.push(h('p', { class: 'ok-line' }, icon('ok'), h('span', { text: 'Rien n\'a changé depuis le dernier envoi : les PC recevraient exactement les mêmes signatures.' })));
  }
  if (!review.lastPublishedVersion) {
    parts.push(h('p', { class: 'review-version', text: 'Premier envoi : les PC équipés recevront leur signature pour la première fois.' }));
  }
  if (first.length) parts.push(changeSection('review-mine', highlight ? 'Ce que vous venez de préparer' : 'Ce qui part', first, review));
  if (also.length) {
    parts.push(changeSection('review-also', highlight || first.length ? 'Cette diffusion comprend aussi…' : 'Changements préparés par des collègues', also, review,
      'Ces changements sont enregistrés et prêts : un envoi aux PC part avec tout ce qui est prêt, quel que soit l\'auteur.'));
  }
  if (!items.length && review.lastPublishedVersion && review.unpublishedParts && review.unpublishedParts.length) {
    parts.push(h('p', { class: 'small-text', text: 'Modifié depuis le dernier envoi : ' + review.unpublishedParts.map((p) => PART_NAMES[p] || p).join(', ') + '.' }));
  }

  // Impact par adresse : les retraits d'abord, toujours visibles.
  if (a) parts.push(...impactView(a, { first: !review.lastPublishedVersion, after: 'Après l\'envoi' }));

  if ((review.drafts || []).length) {
    parts.push(h('section', { class: 'review-drafts', id: 'review-drafts', 'aria-label': 'Brouillons gardés pour plus tard' },
      h('h3', {}, icon('draft'), h('span', { text: 'Gardés pour plus tard — ne partiront pas' })),
      h('ul', {}, review.drafts.map((d) => h('li', {},
        h('a', { href: d.layer === 'ajout' ? '#/banniere/' + encodeURIComponent(d.id) : '#/rules?regle=' + encodeURIComponent(d.id), onclick: closeAndRemember, text: d.name }),
        h('span', { class: 'muted small-text', text: ' — brouillon' + (d.atUtc ? ' ' + (d.by ? 'de ' + d.by + ', ' : '') + 'enregistré ' + momentText(d.atUtc) : '') }))))));
  }

  const warnings = (review.issues || []).filter((i) => String(i.severity).toLowerCase() !== 'error');
  if (warnings.length) {
    parts.push(h('details', { class: 'review-warnings' }, h('summary', { text: plural(warnings.length, 'point d\'attention (n\'empêche pas l\'envoi)', 'points d\'attention (n\'empêchent pas l\'envoi)') }), issuesList(warnings)));
  }
  parts.push(helpTip(['Les PC allumés appliquent l\'envoi en quelques minutes ; un PC éteint l\'applique à son prochain démarrage. Vous suivrez leur confirmation dans « Envois aux PC ».',
    'Le précédent envoi reste dans l\'historique : vous pourrez y revenir.', 'Les nombres comptent des adresses e-mail : une personne peut en avoir plusieurs.'], { label: 'Et ensuite ?' }));
  return { parts, alsoCount: also.length && (highlight || first.length) ? also.length : 0 };
}

// Changements listés, un par élément : { group, id, name, kind, details, stamp }.
function changeItems(review) {
  const c = review.changes;
  if (!c || !c.hasBaseline) return [];
  const stamps = review.stamps || {};
  const list = [];
  for (const [group, key, prefix] of [['rules', 'rules', 'rule:'], ['templates', 'templates', 'template:'], ['directory', 'persons', 'person:']]) {
    for (const it of ((c[key] || {}).items || [])) list.push({ group, id: it.id, name: it.name, kind: it.kind, details: it.details || [], stamp: stamps[prefix + it.id] });
  }
  if ((review.unpublishedParts || []).includes('settings')) list.push({ group: 'settings', id: 'settings', name: 'Réglages (informations par défaut, fuseau horaire)', kind: 'Modified', details: [], stamp: stamps.settings });
  return list;
}

const GROUP_LABEL = { rules: 'Destinataires', templates: 'Signature ou bannière', directory: 'Personne', settings: 'Réglages' };

function changeSection(id, title, items, review, intro) {
  const href = (it) => (it.kind === 'Removed' ? null
    : it.group === 'templates' ? '#/templates/' + encodeURIComponent(it.id)
      : it.group === 'rules' ? '#/rules?regle=' + encodeURIComponent(it.id)
        : it.group === 'directory' ? '#/directory?personne=' + encodeURIComponent(it.id) : '#/settings');
  return h('section', { class: 'review-config', id, 'aria-label': title },
    h('h3', { text: title }),
    intro ? h('p', { class: 'muted small-text', text: intro }) : null,
    h('ul', { class: 'review-config-list' }, items.slice(0, 30).map((it) => {
      const link = href(it);
      const by = stampText(it.stamp, { currentUserId: review.currentUserId, verb: it.kind === 'Removed' ? 'supprimé' : 'préparé' });
      return h('li', {},
        h('span', { class: 'muted small-text', text: GROUP_LABEL[it.group] + ' · ' }),
        link ? h('a', { href: link, onclick: closeAndRemember, text: it.name }) : h('span', { text: it.name }),
        h('span', { class: 'muted', text: ' (' + (KIND[it.kind] || it.kind) + (it.details.length ? ' : ' + it.details.join(', ') : '') + ')' }),
        by ? h('span', { class: 'review-by small-text', text: ' — ' + by }) : null);
    }), items.length > 30 ? h('li', { class: 'muted', text: '… et ' + count(items.length - 30, 'autre changement', 'autres changements') }) : null));
}

// Impact par adresse (revue avant publication, retour arrière) : compteurs puis listes nominatives.
export function impactView(a, { first = false, after = 'Après publication', example = true } = {}) {
  const parts = [h('div', { class: 'review-tiles' },
    tile(a.losingCount, 'perdent leur signature', 'perd sa signature', a.losingCount ? 'danger' : 'neutral', '#review-losing'),
    tile(a.changedCount, 'changent de signature', 'change de signature', a.changedCount ? 'warning' : 'neutral', '#review-changed'),
    tile(a.gainingCount, 'reçoivent une signature', 'reçoit une signature', a.gainingCount ? 'ok' : 'neutral', '#review-gaining'),
    tile(a.unchanged, 'sans changement', 'sans changement', 'neutral', null)),
  h('p', { class: 'muted small-text', text: after + ' : ' + plural(a.withSignature, 'adresse avec signature', 'adresses avec signature') + ' sur ' + a.total + '.' })];
  if (a.losingCount) parts.push(addressSection('review-losing', 'Adresses qui vont perdre leur signature', a.losing, a.losingCount, a.limit, true, example));
  if (a.changedCount) parts.push(addressSection('review-changed', 'Adresses qui changent de signature', a.changed, a.changedCount, a.limit, a.changedCount <= 10, example));
  if (a.gainingCount) parts.push(addressSection('review-gaining', first ? 'Adresses qui vont recevoir une signature' : 'Adresses qui reçoivent une signature', a.gaining, a.gainingCount, a.limit, false, example));
  return parts;
}

function tile(n, many, one, tone, target) {
  const content = [h('span', { class: 'review-tile-value', text: String(n) }), h('span', { class: 'review-tile-label', text: n > 1 ? many : one })];
  return target && n
    ? h('a', { class: 'review-tile ' + tone, href: target, onclick: (e) => { e.preventDefault(); const el = document.getElementById(target.slice(1)); if (el) { el.open = true; el.scrollIntoView({ block: 'start' }); el.querySelector('summary').focus(); } } }, content)
    : h('div', { class: 'review-tile ' + tone }, content);
}

function closeAndRemember(e) {
  const dlg = e.target.closest('dialog');
  rememberReturn(e.target.getAttribute('href'));
  if (dlg) dlg.close('');
}

function addressSection(id, title, items, count, limit, open, example = true) {
  const list = h('ul', { class: 'review-address-list' });
  const more = h('button', { type: 'button', class: 'small' });
  const search = count > 12 ? h('input', { type: 'search', class: 'review-search', placeholder: 'Rechercher un nom ou une adresse…', 'aria-label': 'Rechercher dans : ' + title }) : null;
  let shown = STEP;
  const fold = (t) => String(t || '').normalize('NFD').replace(/[̀-ͯ]/g, '').toLowerCase();
  const draw = () => {
    const q = search ? fold(search.value.trim()) : '';
    const filtered = q ? items.filter((it) => fold(it.name + ' ' + it.address).includes(q)) : items;
    list.replaceChildren(...filtered.slice(0, shown).map((it) => addressRow(it, example)));
    more.hidden = filtered.length <= shown;
    more.textContent = 'Afficher ' + Math.min(STEP, filtered.length - shown) + ' de plus (' + filtered.length + ' au total)';
  };
  more.addEventListener('click', () => { shown += STEP; draw(); });
  if (search) search.addEventListener('input', () => { shown = STEP; draw(); });
  draw();
  return h('details', { class: 'review-section', id, open: open || undefined },
    h('summary', {}, h('strong', { text: title + ' (' + count + ')' })),
    search, list, more,
    count > items.length ? h('p', { class: 'muted small-text', text: 'Liste limitée aux ' + limit + ' premières adresses ; le compteur est complet.' }) : null);
}

function signatureLabel(sig) {
  if (!sig || sig.none) return 'aucune signature';
  const base = sig.personal ? 'sa signature personnelle' : '« ' + (sig.templateName || sig.templateId) + ' »';
  const banners = (sig.additions || []).length ? ' + bannière' + (sig.additions.length > 1 ? 's' : '') + ' « ' + sig.additions.join(' », « ') + ' »' : '';
  return base + banners + (sig.scheduled ? ' (avec période programmée)' : '');
}

function addressRow(item, example = true) {
  const change = item.change === 'losing'
    ? signatureLabel(item.before) + ' → aucune'
    : item.change === 'gaining' ? '→ ' + signatureLabel(item.after) : signatureLabel(item.before) + ' → ' + signatureLabel(item.after);
  return h('li', { class: 'review-address ' + item.change },
    h('div', { class: 'review-address-who' }, h('strong', { text: item.name }), h('span', { class: 'muted small-text', text: item.address })),
    h('div', { class: 'review-address-what' }, h('span', { text: change }), h('span', { class: 'muted small-text', text: item.detail })),
    example ? h('button', { type: 'button', class: 'small', text: 'Avant / après', 'aria-label': 'Voir avant / après pour ' + item.name, onclick: () => showExample(item.address) }) : null);
}

async function showExample(address) {
  const r = await api('GET', '/api/publications/review/example?address=' + encodeURIComponent(address));
  if (!r.ok) { notify((r.data && r.data.message) || 'Exemple indisponible.', { kind: 'error' }); return; }
  const ex = r.data;
  const side = (title, s) => h('div', { class: 'example-side' },
    h('h3', { text: title }),
    s ? [h('p', { class: 'muted small-text', text: (s.complement ? 'Sa signature personnelle, avec ce qui s\'ajoute dessous' : 'Signature « ' + (s.templateName || '?') + ' »') + ' · « ' + (s.ruleName || '?') + ' »' }), previewFrame(s.html, { personal: s.complement ? ex.name : null })]
      : h('p', { class: 'muted', text: 'Aucune signature.' }));
  await alertDialog({
    title: 'Avant / après — ' + ex.name,
    message: h('p', { class: 'muted small-text', text: ex.address }),
    details: h('div', { class: 'example-grid' }, side('Aujourd\'hui (dernier envoi)', ex.before), side('Après l\'envoi', ex.after)),
    className: 'dialog-wide',
  });
}
