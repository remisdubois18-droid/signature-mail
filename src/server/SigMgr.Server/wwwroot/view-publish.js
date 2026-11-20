// Publication : saisie en cours enregistrée d'abord, revue d'impact (ce qui change, adresse par adresse), confirmation,
// puis suivi de la publication. Le bilan est toujours calculé par la console sur ce qui est ENREGISTRÉ ; un jeton
// garantit que ce qui est publié est exactement ce qui a été vérifié (sinon le bilan est actualisé).
import {
  h, api, icon, notify, alertDialog, choiceDialog, pendingEdits, saveCurrentEdits, refreshStatus, issuesList,
  frDateTime, previewFrame, rememberReturn, helpTip,
} from './core.js';

const PART_NAMES = { templates: 'modèles', rules: 'affectations', directory: 'annuaire', settings: 'informations par défaut' };
const KIND = { Added: 'ajouté', Removed: 'supprimé', Modified: 'modifié' };
const plural = (n, one, many) => n + ' ' + (n > 1 ? many : one);
const STEP = 50;

let busy = false;

// Point d'entrée du bouton « Publier » (en-tête, tableau de bord, bandeau).
// focus (facultatif) : section à ouvrir d'emblée (« review-losing », « review-changed », « review-gaining »).
export async function publishFlow({ focus } = {}) {
  if (busy) return null;
  busy = true;
  try {
    if (!(await settlePendingEdits('publier'))) return null;
    return await openReview({ allowPublish: true, focus });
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
    message: [pending, 'Seul ce qui est enregistré peut être publié. Enregistrez d\'abord : le bilan sera calculé sur ce que vous venez d\'enregistrer.'],
    choices: [{ value: 'back', label: 'Revenir à ma saisie' }, { value: 'save', label: 'Enregistrer et vérifier', kind: 'primary' }],
  });
  if (choice !== 'save') return false;
  const saved = await saveCurrentEdits();
  if (!saved.ok) {
    await alertDialog({
      title: 'Enregistrement impossible',
      message: [saved.message, 'Votre saisie est toujours à l\'écran : corrigez-la, puis cliquez de nouveau sur « Publier ». Rien n\'a été publié.'],
      closeLabel: 'Revenir à ma saisie',
    });
    return false;
  }
  await refreshStatus();
  notify('Modifications enregistrées. Voici leur impact.', { kind: 'success' });
  return true;
}

// ---------- revue d'impact ----------

async function loadReview() {
  const r = await api('GET', '/api/publications/review');
  return r.ok ? r.data : null;
}

async function openReview({ allowPublish, focus }) {
  let review = await loadReview();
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
    dialog.querySelector('h2').textContent = review.lastPublishedVersion
      ? 'Vérifier les changements avant de publier la version ' + review.nextVersion
      : 'Vérifier avant la première publication';
    body.replaceChildren(...reviewContent(review));
    publishButton.replaceChildren(icon('publish'), h('span', { text: 'Publier la version ' + review.nextVersion }));
    publishButton.disabled = !review.canPublish;
    publishButton.title = review.canPublish ? '' : 'Corrigez d\'abord les erreurs indiquées.';
  };
  draw();

  let published = null;
  publishButton.addEventListener('click', async () => {
    publishButton.disabled = true;
    cancel.disabled = true;
    notice.replaceChildren(h('p', { class: 'muted', text: 'Publication en cours…' }));
    const r = await api('POST', '/api/publish', { reviewToken: review.token });
    cancel.disabled = false;
    if (r.ok) {
      published = r.data;
      dialog.close('ok');
      return;
    }
    if (r.status === 409) {
      const fresh = await loadReview();
      if (fresh) review = fresh;
      draw();
      notice.replaceChildren(h('div', { class: 'warning-box' }, icon('alert'),
        h('p', { text: (r.data && r.data.message) || 'La configuration a changé depuis votre vérification : le bilan a été actualisé.' })));
      notice.focus();
      return;
    }
    const fresh = await loadReview();
    if (fresh) review = fresh;
    draw();
    notice.replaceChildren(h('div', { class: 'error-box', role: 'alert' }, h('p', { text: 'Publication impossible : ' + ((r.data && r.data.message) || 'erreur de la console') + '. Rien n\'a été envoyé aux postes.' }),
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
    notify('Version ' + published.version + ' publiée.', { kind: 'success' });
    location.hash = '#/publications/' + published.version;
    return published;
  }
  if (opener && opener.isConnected && typeof opener.focus === 'function') opener.focus();
  return null;
}

function reviewContent(review) {
  const parts = [];
  parts.push(h('p', { class: 'review-version' },
    h('strong', { text: 'Version ' + review.nextVersion + ' en préparation' }),
    review.lastPublishedVersion
      ? ' · dernière version publiée : ' + review.lastPublishedVersion + (review.lastPublishedAtUtc ? ' (' + frDateTime(review.lastPublishedAtUtc) + ')' : '')
      : ' · rien n\'a encore été publié.'));

  if (!review.canPublish) {
    parts.push(h('div', { class: 'error-box', role: 'alert' },
      h('p', {}, h('strong', { text: 'Publication impossible pour l\'instant.' }), ' Corrigez ces points (rien n\'est envoyé aux postes) :'),
      issuesList((review.issues || []).filter((i) => String(i.severity).toLowerCase() === 'error'))));
    return parts;
  }

  const a = review.addresses;
  if (review.lastPublishedVersion && review.hasUnpublishedChanges === false && a && a.changedCount + a.gainingCount + a.losingCount === 0) {
    parts.push(h('div', { class: 'ok-box', text: 'Rien n\'a changé depuis la version ' + review.lastPublishedVersion + ' : publier renverra exactement les mêmes signatures aux postes.' }));
  }

  // Ce qui a été modifié dans la configuration.
  if (review.changes && review.changes.hasBaseline) parts.push(configChanges(review.changes));
  else if (review.lastPublishedVersion && review.unpublishedParts && review.unpublishedParts.length) {
    parts.push(h('p', { class: 'small-text', text: 'Modifié depuis la dernière publication : ' + review.unpublishedParts.map((p) => PART_NAMES[p] || p).join(', ') + '.' }));
  }

  // Impact par adresse : les retraits d'abord, toujours visibles.
  if (a) parts.push(...impactView(a, { first: !review.lastPublishedVersion }));

  const warnings = (review.issues || []).filter((i) => String(i.severity).toLowerCase() !== 'error');
  if (warnings.length) {
    parts.push(h('details', { class: 'review-warnings' }, h('summary', { text: plural(warnings.length, 'point d\'attention (n\'empêche pas de publier)', 'points d\'attention (n\'empêchent pas de publier)') }), issuesList(warnings)));
  }
  parts.push(helpTip(['Les postes Outlook allumés appliquent la nouvelle version en quelques minutes. La version actuelle reste dans l\'historique : vous pourrez y revenir.',
    'Les nombres comptent des adresses d\'envoi : une personne peut en avoir plusieurs.'], { label: 'Et ensuite ?' }));
  return parts;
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

function configChanges(changes) {
  const groups = [['Modèles', changes.templates, 'templates'], ['Affectations', changes.rules, 'rules'], ['Annuaire', changes.persons, 'directory']]
    .filter(([, g]) => g && g.added + g.removed + g.modified > 0);
  if (!groups.length) return h('p', { class: 'small-text', text: 'Aucun modèle, aucune affectation ni aucune personne modifiés depuis la version ' + changes.comparedToVersion + '.' });
  return h('section', { class: 'review-config', 'aria-label': 'Ce qui a été modifié' },
    h('h3', { text: 'Ce qui a été modifié' }),
    h('ul', { class: 'review-config-list' }, groups.map(([title, g, view]) => {
      const listed = g.items || [];
      const rest = g.added + g.removed + g.modified - listed.length;
      return h('li', {}, h('strong', { text: title + ' : ' }),
        listed.slice(0, 8).map((item, i) => [i ? ', ' : '',
          item.kind !== 'Removed' && view !== 'directory'
            ? h('a', { href: '#/' + view + (view === 'templates' ? '/' + encodeURIComponent(item.id) : '?regle=' + encodeURIComponent(item.id)), onclick: closeAndRemember, text: item.name })
            : h('span', { text: item.name }),
          h('span', { class: 'muted', text: ' (' + (KIND[item.kind] || item.kind) + (item.details && item.details.length ? ' : ' + item.details.join(', ') : '') + ')' })]).flat(),
        listed.length > 8 || rest > 0 ? h('span', { class: 'muted', text: ' … et ' + (rest + Math.max(0, listed.length - 8)) + ' autre(s)' }) : null);
    })));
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
  return '« ' + (sig.templateName || sig.templateId) + ' »' + (sig.scheduled ? ' (avec campagne programmée)' : '');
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
    s ? [h('p', { class: 'muted small-text', text: 'Modèle « ' + (s.templateName || '?') + ' » · affectation « ' + (s.ruleName || '?') + ' »' }), previewFrame(s.html, { personal: s.complement ? ex.name : null })]
      : h('p', { class: 'muted', text: 'Aucune signature.' }));
  await alertDialog({
    title: 'Avant / après — ' + ex.name,
    message: h('p', { class: 'muted small-text', text: ex.address }),
    details: h('div', { class: 'example-grid' }, side('Aujourd\'hui (dernière version publiée)', ex.before), side('Après publication', ex.after)),
    className: 'dialog-wide',
  });
}
