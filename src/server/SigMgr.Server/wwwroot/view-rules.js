// ---------- écran « Destinataires et périodes » (chantier R2 de la refonte, docs/chantiers/refonte-destinataires.md) ----------
// Liste en trois rubriques, une phrase par ligne :
//   « Signature de chacun » — lignes lues de haut en bas, la première qui concerne une personne décide (ordre) ;
//   « Bannières et images ajoutées sous la signature » — elles s'empilent sous la signature de chacun ;
//   « Brouillons » — gardés pour plus tard, jamais envoyés, repris là où on les a laissés (auteur et heure).
// Formulaire « Choisir qui reçoit une signature » : signature (de l'organisation, personnelle, aucune), pour qui (un ou
// plusieurs groupes ou personnes, exceptions), quand (dates incluses), vérification sur la saisie (inclus, exclus,
// couverts par une ligne plus haut, avant / pendant / après), puis « Enregistrer pour plus tard » (brouillon) ou
// « Enregistrer » (prête à envoyer). Enregistrer n'envoie jamais rien aux PC : l'envoi reste un geste explicite.
// Une ligne est enregistrée seule (PUT /api/rules/{id}) ; l'ordre est enregistré avec la révision (PUT /api/rules?revision=,
// refusé si un collègue a modifié entre-temps).
import {
  state, h, api, icon, notify, issuesList, debounce, isoToday, loadAll, refreshStatus, publishNow, session,
  setLeaveGuard, contextLink, goWithReturn, choiceDialog, emptyState, pageHeader, helpTip, previewFrame,
} from './core.js';
import {
  ruleSentence, ruleState, stateBadge, stampText, audiencePicker, periodPicker, templateName, ruleLabel, plural,
  targetsOf, dayTextAuto, personalExampleHtml,
} from './ui-commun.js';
import { autoName, isAddition, bannerTemplateIds, editHref, isCampaign } from './ui-affectations-text.js';
import { renumbered, asLive, coverageFor, gapView, compareRules, changesView, timelineFor, timelineView, checkDates } from './ui-affectations-checks.js';
import { liveSignatureRules, stopRule, resumeRule, deleteRule, duplicateRule, NEXT_SEND } from './ui-affectations-actions.js';

const clone = (r) => JSON.parse(JSON.stringify(r));
const byPriority = (a, b) => (a.priority - b.priority) || (a.id < b.id ? -1 : a.id > b.id ? 1 : 0);
const href = (id) => '#/campagne/' + encodeURIComponent(id);

export async function renderRules(main, detail, params) {
  const p = params || new URLSearchParams();
  if (p.get('regle') || p.get('nouvelle')) return renderForm(main, p);
  return renderList(main, p);
}

async function currentUserId() {
  const s = await session();
  return s && s.user ? s.user.id : null;
}

// Menu « ⋯ » d'une ligne (actions secondaires). items : [{ label, onClick, danger }].
function moreMenu(label, items) {
  const menu = h('details', { class: 'more-menu' },
    h('summary', { 'aria-label': 'Autres actions pour « ' + label + ' »', title: 'Autres actions' }, h('span', { 'aria-hidden': 'true', text: '⋯' })),
    h('div', { class: 'menu-items', role: 'menu' }, items.filter(Boolean).map((it) => h('button', {
      type: 'button', role: 'menuitem', class: 'menu-item' + (it.danger ? ' danger' : ''), text: it.label,
      onclick: (e) => { e.target.closest('details').open = false; it.onClick(); },
    }))));
  menu.addEventListener('keydown', (e) => { if (e.key === 'Escape' && menu.open) { e.stopPropagation(); menu.open = false; menu.querySelector('summary').focus(); } });
  return menu;
}

// =====================================================================================================================
// LISTE
// =====================================================================================================================

async function renderList(main, params) {
  const today = isoToday();
  const recent = params.get('enregistree');
  const [travauxRes, me] = await Promise.all([api('GET', '/api/travaux'), currentUserId()]);
  const travaux = travauxRes.ok && travauxRes.data ? travauxRes.data : { drafts: [], campaigns: [] };
  // Nombre de personnes (premier jour utile) et type (bannière, image, signature) des campagnes et brouillons.
  const lines = new Map([...(travaux.drafts || []), ...(travaux.campaigns || [])].map((l) => [l.rule.id, l]));
  const sentState = (r) => ruleState(r, state.ruleStates[r.id], today);

  let saved = liveSignatureRules();
  let order = saved.slice();
  let summary = new Map(); // ligne (objet) → bilan
  let impact = null;
  let ordering = false;
  let dragged = null;
  const live = h('div', { class: 'sr-only', 'aria-live': 'polite', id: 'rules-live' });
  const list = h('ol', { class: 'assign-list', id: 'assign-list', 'aria-label': 'Signature de chacun, de la première à la dernière ligne de la liste' });
  const orderPanel = h('section', { class: 'card stack order-panel', id: 'order-panel', hidden: true, 'aria-labelledby': 'order-title', tabindex: '-1' });
  const issuesBox = h('div', { id: 'rules-issues' });
  const orderButton = h('button', { type: 'button', id: 'order-mode', class: 'small', text: 'Changer l\'ordre', onclick: () => startOrdering() });
  const pendingOrder = () => order.length !== saved.length || order.some((r, i) => r !== saved[i]);

  setLeaveGuard(() => (pendingOrder() ? 'Le nouvel ordre de la liste « Signature de chacun » n\'est pas enregistré.' : null), { save: () => validateOrder() });

  const refresh = async () => { await loadAll(); await renderList(main, new URLSearchParams()); };

  // ---------- mode « Changer l'ordre » (signature de chacun seulement) ----------

  function startOrdering() { ordering = true; draw(); drawOrderPanel(); orderPanel.focus(); }

  function stopOrdering() {
    ordering = false; order = saved.slice(); impact = null;
    draw(); drawOrderPanel(); refreshSummary(); orderButton.focus();
  }

  function move(from, to, focus) {
    if (to < 0 || to >= order.length || from === to) return;
    const [rule] = order.splice(from, 1);
    order.splice(to, 0, rule);
    draw();
    live.textContent = '« ' + ruleLabel(rule) + ' » : ' + (to + 1) + 'e sur ' + order.length + '. Nouvel ordre non enregistré.';
    const li = list.children[to];
    if (li && focus) {
      const wanted = focus === 'handle' ? li.querySelector('.drag-handle') : li.querySelector('.move-' + focus);
      const target = wanted && !wanted.disabled ? wanted : li.querySelector('.drag-handle');
      if (target) target.focus();
    }
    orderChanged();
  }

  const orderChanged = debounce(async () => {
    refreshSummary();
    impact = null;
    drawOrderPanel();
    if (!pendingOrder()) return;
    const snapshot = order.slice();
    const result = await compareRules(saved, order);
    if (snapshot.some((r, i) => r !== order[i])) return;
    impact = result;
    drawOrderPanel();
  }, 350);

  function drawOrderPanel() {
    const pending = pendingOrder();
    orderPanel.hidden = !ordering;
    orderPanel.classList.toggle('pending', pending);
    orderButton.hidden = ordering || order.length < 2;
    list.classList.toggle('ordering', ordering);
    if (pending) document.body.dataset.unsaved = '1'; else delete document.body.dataset.unsaved;
    if (!ordering) { orderPanel.replaceChildren(); return; }
    if (!pending) {
      orderPanel.replaceChildren(
        h('h2', { id: 'order-title', text: 'Changer l\'ordre' }),
        h('p', { class: 'small-text', text: 'Faites glisser ⠿ ou utilisez ↑ ↓. La ligne la plus haute qui concerne une personne décide de sa signature.' }),
        h('div', { class: 'row' }, h('button', { type: 'button', id: 'order-done', text: 'Terminer', onclick: stopOrdering })));
      return;
    }
    const validate = h('button', { type: 'button', class: 'primary', id: 'order-validate', text: 'Enregistrer le nouvel ordre', disabled: !impact || Boolean(impact.error) || undefined, onclick: () => validateOrder() });
    orderPanel.replaceChildren(
      h('h2', { id: 'order-title', text: 'Nouvel ordre, pas encore enregistré' }),
      changesView(impact, { empty: 'Personne ne change de signature avec ce nouvel ordre.', title: (n) => plural(n, 'personne changera de signature', 'personnes changeront de signature') }),
      h('p', { class: 'small-text muted', text: NEXT_SEND }),
      h('div', { class: 'row' },
        h('button', { type: 'button', text: 'Annuler', id: 'order-cancel', onclick: () => { stopOrdering(); live.textContent = 'Ordre d\'origine rétabli.'; } }),
        validate));
  }

  // Nouvel ordre : la liste complète est renvoyée avec la révision lue (refusée si un collègue a enregistré entre-temps).
  // Les bannières ne bougent pas ; un brouillon garde sa place devant la même ligne qu'avant.
  async function validateOrder() {
    const newPriority = new Map(order.map((r, i) => [r.id, (i + 1) * 10]));
    const all = state.rules.map((r) => {
      if (isAddition(r)) return r;
      if (!r.draft) return { ...r, priority: newPriority.get(r.id) };
      const next = saved.find((x) => byPriority(r, x) < 0);
      return { ...r, priority: next ? newPriority.get(next.id) - 5 : (order.length + 1) * 10 };
    });
    const r = await api('PUT', '/api/rules?revision=' + encodeURIComponent(state.rulesRevision || ''), all);
    if (r.status === 409) {
      notify('Un collègue a modifié la liste entre-temps : elle vient d\'être actualisée. Refaites votre changement d\'ordre.', { kind: 'warning', timeout: 12000 });
      ordering = false; order = saved.slice();
      delete document.body.dataset.unsaved;
      await refresh();
      return { ok: false, message: 'Un collègue a modifié la liste entre-temps : refaites votre changement d\'ordre.' };
    }
    if (!r.ok) {
      const message = (r.data && r.data.message) || 'Enregistrement impossible.';
      notify('Nouvel ordre non enregistré : ' + message + ' Votre ordre est conservé à l\'écran : réessayez.', { kind: 'error' });
      return { ok: false, message: 'Nouvel ordre non enregistré : ' + message };
    }
    ordering = false;
    delete document.body.dataset.unsaved;
    order = saved = []; // la liste est relue ci-dessous
    notify('Nouvel ordre enregistré. ' + NEXT_SEND, { kind: 'success' });
    await refreshStatus();
    await refresh();
    const button = document.getElementById('order-mode');
    if (button && !button.hidden) button.focus({ preventScroll: true });
    return { ok: true };
  }

  // ---------- nombre de personnes ----------

  const refreshSummary = debounce(async () => {
    const snapshot = order.slice();
    if (!snapshot.length) return;
    const r = await api('POST', '/api/rules/summary', { rules: renumbered(snapshot), date: today });
    if (!r.ok || !Array.isArray(r.data) || snapshot.some((x, i) => x !== order[i])) return;
    summary = new Map(r.data.map((s) => [snapshot[s.index], s]));
    list.querySelectorAll('.assign-row').forEach((li, i) => {
      const old = li.querySelector('.assign-who-cell');
      if (old && order[i]) old.replaceWith(whoCell(order[i]));
    });
  }, 150);

  const peopleText = (n, rule) => (rule.action === 'NoSignature' ? plural(n, 'personne sans signature', 'personnes sans signature') : plural(n, 'personne', 'personnes'));

  // « 42 personnes pendant la campagne » : ouvre « Signature de chacun » filtré, à la date de référence.
  function whoCell(rule) {
    const s = summary.get(rule);
    if (!s) return h('div', { class: 'assign-who-cell' }, h('span', { class: 'muted small-text', text: 'calcul…' }));
    if (rule.enabled === false) return h('div', { class: 'assign-who-cell' }, h('span', { class: 'muted small-text', text: 'concernerait ' + plural(s.population, 'personne', 'personnes') }));
    const ref = s.referenceDate;
    const when = s.state === 'upcoming' ? 'pendant la campagne' : s.state === 'ended' ? 'au dernier jour' : null;
    return h('div', { class: 'assign-who-cell' }, contextLink({
      href: '#/result/rule:' + encodeURIComponent(rule.id) + (ref !== today ? '?date=' + ref : ''), text: peopleText(s.applied, rule), className: 'assign-who',
      attrs: { 'data-count': String(s.applied), title: 'Voir ces personnes dans « Signature de chacun »' },
      children: when ? [' ', h('span', { class: 'assign-when', text: when })] : [],
    }));
  }

  // Nombre de personnes d'une bannière ou d'un brouillon (calculé par la console, premier jour utile).
  function travauxWho(rule, { draft = false } = {}) {
    const line = lines.get(rule.id);
    if (!line) return h('div', { class: 'assign-who-cell' });
    const text = (draft ? 'concernerait ' : '') + plural(line.audience, 'personne', 'personnes');
    if (draft) return h('div', { class: 'assign-who-cell' }, h('span', { class: 'muted small-text', text }));
    const ref = rule.validFrom && rule.validFrom > today ? rule.validFrom : null;
    return h('div', { class: 'assign-who-cell' }, contextLink({
      href: '#/result/rule:' + encodeURIComponent(rule.id) + (ref ? '?date=' + ref : ''), text, className: 'assign-who',
      attrs: { 'data-count': String(line.audience), title: 'Voir ces personnes dans « Signature de chacun »' },
      children: ref ? [' ', h('span', { class: 'assign-when', text: 'pendant la campagne' })] : [],
    }));
  }

  // Ligne secondaire : état, nom (s'il n'est pas déjà dans la phrase), exceptions, « modifiable par la personne ».
  // Le nom n'est montré que s'il apporte quelque chose : « Direction » sous « Le groupe Direction reçoit… » serait un doublon.
  function nameAdds(rule, sentenceText) {
    const fold = (t) => String(t || '').normalize('NFD').replace(/[̀-ͯ]/g, '').toLowerCase();
    const words = (t) => fold(t).split(/[^a-z0-9]+/).filter(Boolean);
    const said = new Set(words(sentenceText));
    return !words(ruleLabel(rule)).every((w) => said.has(w));
  }

  function subLine(rule, st, { isDefault, sentenceText, stamp } = {}) {
    const nameShown = nameAdds(rule, sentenceText);
    const items = [];
    if (nameShown) items.push(h('span', { class: 'assign-name', text: ruleLabel(rule) }));
    const exceptions = (rule.exclusions || []).length;
    if (exceptions) items.push(h('span', { text: plural(exceptions, 'exception', 'exceptions') }));
    if (rule.lock === 'FillOnly' && rule.action === 'ApplyTemplate') items.push(h('span', { text: 'modifiable par la personne' }));
    if (stamp) items.push(h('span', { class: 'assign-stamp', text: stamp }));
    // Une ligne permanente déjà envoyée est « active » : inutile de le répéter sur chaque ligne.
    const showState = !(st === 'active' && !rule.validFrom && !rule.validUntil);
    const pills = [showState ? stateBadge(st) : null, isDefault ? h('span', { class: 'pill neutral', title: 'Pour toutes les personnes qu\'aucune ligne plus haut ne concerne.', text: 'Par défaut' }) : null].filter(Boolean);
    return h('p', { class: 'assign-sub', hidden: !(pills.length || items.length) || undefined },
      pills,
      nameShown ? null : h('span', { class: 'assign-name', hidden: true, text: ruleLabel(rule) }),
      items.map((item, i) => [i ? h('span', { class: 'sep', 'aria-hidden': 'true', text: ' · ' }) : null, item]).flat());
  }

  // Une ligne : clic n'importe où (hors liens et boutons) → fiche de la campagne, si c'en est une.
  function rowShell(rule, classes, children, open) {
    const li = h('li', { class: 'assign-row ' + classes + (rule.id === recent ? ' recent' : ''), 'data-rule-id': rule.id }, children);
    if (open) {
      li.classList.add('openable');
      li.addEventListener('click', (e) => { if (!e.target.closest('a, button, summary, details, input')) goWithReturn(open); });
    }
    return li;
  }

  // ---------- rubrique « Signature de chacun » ----------

  function handleFor(rule, index) {
    const handle = h('button', { type: 'button', class: 'drag-handle', 'aria-label': 'Déplacer « ' + ruleLabel(rule) + ' » (' + (index + 1) + 'e de la liste) : flèches haut et bas', title: 'Glisser pour changer l\'ordre, ou flèches haut/bas au clavier', text: '⠿' });
    handle.addEventListener('keydown', (e) => {
      if (e.key === 'ArrowUp') { e.preventDefault(); move(index, index - 1, 'handle'); }
      if (e.key === 'ArrowDown') { e.preventDefault(); move(index, index + 1, 'handle'); }
    });
    handle.addEventListener('pointerdown', () => { handle.closest('li').draggable = true; });
    return handle;
  }

  function moveButtons(rule, index) {
    return h('span', { class: 'move-buttons' },
      h('button', { type: 'button', class: 'small move move-up', text: '↑', 'aria-label': 'Monter « ' + ruleLabel(rule) + ' »', disabled: index === 0 || undefined, onclick: () => move(index, index - 1, 'up') }),
      h('button', { type: 'button', class: 'small move move-down', text: '↓', 'aria-label': 'Descendre « ' + ruleLabel(rule) + ' »', disabled: index === order.length - 1 || undefined, onclick: () => move(index, index + 1, 'down') }));
  }

  function attachDrag(li, index) {
    li.addEventListener('dragstart', (e) => { dragged = index; li.classList.add('dragging'); e.dataTransfer.effectAllowed = 'move'; e.dataTransfer.setData('text/plain', String(index)); });
    li.addEventListener('dragend', () => { li.draggable = false; li.classList.remove('dragging'); dragged = null; list.querySelectorAll('.drop-target').forEach((x) => x.classList.remove('drop-target')); });
    li.addEventListener('dragover', (e) => { if (dragged === null) return; e.preventDefault(); li.classList.add('drop-target'); });
    li.addEventListener('dragleave', () => li.classList.remove('drop-target'));
    li.addEventListener('drop', (e) => { e.preventDefault(); const from = dragged; dragged = null; if (from !== null) move(from, index); });
  }

  const actionItems = (rule) => [
    isCampaign(rule) ? { label: 'Modifier', onClick: () => goWithReturn(editHref(rule)) } : null,
    { label: 'Dupliquer', onClick: () => duplicateRule(rule) },
    rule.enabled === false ? { label: 'Reprendre', onClick: async () => { if ((await resumeRule(rule) || {}).ok) refresh(); } } : { label: 'Arrêter', onClick: async () => { if ((await stopRule(rule) || {}).ok) refresh(); } },
    { label: 'Supprimer', danger: true, onClick: async () => { if ((await deleteRule(rule) || {}).ok) refresh(); } },
  ];

  function signatureRow(rule, index) {
    const st = sentState(rule);
    const isDefault = targetsOf(rule).some((t) => t.kind === 'All') && !(rule.exclusions || []).length && index === order.length - 1;
    const phrase = ruleSentence(rule, { className: 'assign-sentence rule-sentence' });
    const campaign = isCampaign(rule);
    const main = contextLink({
      href: campaign ? href(rule.id) : '#/rules?regle=' + encodeURIComponent(rule.id), text: campaign ? 'Voir la fiche' : 'Modifier', className: 'btn-link',
      attrs: { 'aria-label': (campaign ? 'Voir la fiche de « ' : 'Modifier « ') + ruleLabel(rule) + ' »' },
    });
    const li = rowShell(rule, 'state-' + st, [
      ordering ? handleFor(rule, index) : null,
      h('span', { class: 'assign-rank', 'aria-hidden': 'true', title: (index + 1) + 'e de la liste', text: String(index + 1) }),
      h('div', { class: 'assign-main' }, phrase, subLine(rule, st, { isDefault, sentenceText: phrase.textContent })),
      whoCell(rule),
      h('div', { class: 'assign-actions' }, ordering ? moveButtons(rule, index) : [main, moreMenu(ruleLabel(rule), actionItems(rule))]),
    ], !ordering && campaign ? href(rule.id) : null);
    if (ordering) attachDrag(li, index);
    return li;
  }

  function draw() {
    list.replaceChildren(...order.map(signatureRow));
    if (!order.length) {
      list.replaceChildren(h('li', {}, emptyState({ icon: 'rules', text: 'Aucune ligne : personne ne reçoit de signature de l\'organisation.' })));
    }
  }

  // ---------- rubrique « Bannières et images ajoutées sous la signature » ----------

  const banners = state.rules.filter((r) => isAddition(r) && !r.draft);
  const bannerRow = (rule) => {
    const st = sentState(rule);
    const phrase = ruleSentence(rule, { className: 'assign-sentence rule-sentence' });
    const kind = (lines.get(rule.id) || {}).kind;
    return rowShell(rule, 'banner-row state-' + st, [
      h('span', { class: 'assign-rank banner-icon', 'aria-hidden': 'true' }, icon(kind === 'image' ? 'image' : 'banner')),
      h('div', { class: 'assign-main' }, phrase, subLine(rule, st, { sentenceText: phrase.textContent })),
      st === 'terminee' || st === 'arretee' ? h('div', { class: 'assign-who-cell' }) : travauxWho(rule),
      h('div', { class: 'assign-actions' },
        contextLink({ href: href(rule.id), text: 'Voir la fiche', className: 'btn-link', attrs: { 'aria-label': 'Voir la fiche de « ' + ruleLabel(rule) + ' »' } }),
        moreMenu(ruleLabel(rule), [
          { label: 'Modifier', onClick: () => goWithReturn(editHref(rule, kind)) },
          { label: 'Dupliquer', onClick: () => duplicateRule(rule) },
          rule.enabled === false ? { label: 'Reprendre', onClick: async () => { if ((await resumeRule(rule) || {}).ok) refresh(); } } : { label: 'Arrêter', onClick: async () => { if ((await stopRule(rule) || {}).ok) refresh(); } },
          { label: 'Supprimer', danger: true, onClick: async () => { if ((await deleteRule(rule) || {}).ok) refresh(); } },
        ])),
    ], href(rule.id));
  };
  const current = banners.filter((r) => !['terminee', 'arretee'].includes(sentState(r))).sort((a, b) => String(a.validFrom || '').localeCompare(String(b.validFrom || '')));
  const past = banners.filter((r) => ['terminee', 'arretee'].includes(sentState(r)));
  const bannerSection = h('section', { class: 'rules-section', id: 'banners', 'aria-labelledby': 'banners-title' },
    h('div', { class: 'section-head' },
      h('div', {}, h('h2', { id: 'banners-title', text: 'Bannières et images ajoutées sous la signature' }),
        h('p', { class: 'muted small-text', text: 'Elles s\'ajoutent sous la signature de chacun (celle de l\'organisation ou la sienne), sans la remplacer ; plusieurs bannières s\'empilent.' })),
      h('div', { class: 'row' },
        h('a', { class: 'btn-link', href: '#/banniere', id: 'banner-new' }, icon('plus'), h('span', { text: 'Ajouter une bannière' })),
        h('a', { class: 'btn-link', href: '#/image' }, icon('image'), h('span', { text: 'Retirer ou remplacer une image' })))),
    current.length ? h('ol', { class: 'assign-list', id: 'banner-list' }, current.map(bannerRow)) : h('p', { class: 'muted empty-line', id: 'banner-empty', text: 'Aucune bannière en cours ni programmée.' }),
    past.length ? h('details', { class: 'fold past-fold', id: 'banner-past' }, h('summary', { text: 'Terminées ou arrêtées (' + past.length + ')' }), h('ol', { class: 'assign-list' }, past.map(bannerRow))) : null);

  // ---------- rubrique « Brouillons » ----------

  const drafts = state.rules.filter((r) => r.draft).sort((a, b) => String((state.ruleStamps[b.id] || {}).atUtc || '').localeCompare(String((state.ruleStamps[a.id] || {}).atUtc || '')));
  const draftRow = (rule) => {
    const phrase = ruleSentence(rule, { className: 'assign-sentence rule-sentence' });
    const kind = (lines.get(rule.id) || {}).kind;
    const stamp = stampText(state.ruleStamps[rule.id], { currentUserId: me });
    const what = isAddition(rule) ? (kind === 'image' ? 'Image' : 'Bannière') : 'Signature de chacun';
    return rowShell(rule, 'draft-row state-brouillon', [
      h('span', { class: 'assign-rank banner-icon', 'aria-hidden': 'true' }, icon('draft')),
      h('div', { class: 'assign-main' }, phrase,
        h('p', { class: 'assign-sub' }, stateBadge('brouillon'), h('span', { class: 'draft-kind', text: what }),
          nameAdds(rule, phrase.textContent) ? [h('span', { class: 'sep', 'aria-hidden': 'true', text: ' · ' }), h('span', { class: 'assign-name', text: ruleLabel(rule) })] : h('span', { class: 'assign-name', hidden: true, text: ruleLabel(rule) }),
          stamp ? [h('span', { class: 'sep', 'aria-hidden': 'true', text: ' · ' }), h('span', { class: 'assign-stamp', text: stamp.charAt(0).toUpperCase() + stamp.slice(1) })] : null)),
      travauxWho(rule, { draft: true }),
      h('div', { class: 'assign-actions' },
        contextLink({ href: editHref(rule, kind), text: 'Reprendre', className: 'btn-link', attrs: { 'aria-label': 'Reprendre le brouillon « ' + ruleLabel(rule) + ' »' } }),
        moreMenu(ruleLabel(rule), [
          isCampaign(rule) ? { label: 'Voir la fiche', onClick: () => goWithReturn(href(rule.id)) } : null,
          { label: 'Supprimer le brouillon', danger: true, onClick: async () => { if ((await deleteRule(rule) || {}).ok) refresh(); } },
        ])),
    ], null);
  };
  const draftSection = h('section', { class: 'rules-section', id: 'drafts', 'aria-labelledby': 'drafts-title' },
    h('div', { class: 'section-head' }, h('div', {}, h('h2', { id: 'drafts-title', text: 'Brouillons' }),
      h('p', { class: 'muted small-text', text: 'Gardés pour plus tard : rien n\'est envoyé aux PC, même quand un collègue envoie ses changements.' }))),
    drafts.length ? h('ol', { class: 'assign-list', id: 'draft-list' }, drafts.map(draftRow)) : h('p', { class: 'muted empty-line', id: 'draft-empty', text: 'Aucun brouillon.' }));

  // ---------- en haut : ce qui vient d'être enregistré, ce qui attend l'envoi ----------

  const ready = state.rules.filter((r) => !r.draft && ['new', 'changed'].includes(state.ruleStates[r.id]));
  const status = h('p', { class: 'rules-status small-text', id: 'rules-status' },
    ready.length ? [icon('clock'), h('span', { text: plural(ready.length, 'ligne prête', 'lignes prêtes') + ' à envoyer : ' + (ready.length > 1 ? 'elles partiront' : 'elle partira') + ' au prochain envoi aux PC. ' })]
      : [icon('ok'), h('span', { text: 'Tout ce qui est prêt a été envoyé aux PC. ' })],
    drafts.length ? h('a', { href: '#drafts', class: 'status-link', onclick: (e) => { e.preventDefault(); draftSection.scrollIntoView({ block: 'start' }); }, text: plural(drafts.length, 'brouillon gardé', 'brouillons gardés') + ' pour plus tard' }) : null);
  const doneBox = recentNotice(recent);

  const issues = (await api('GET', '/api/rules')).data;
  showIssues(issues && issues.issues);
  function showIssues(list2) {
    const byId = new Map(state.rules.map((r) => [r.id, r]));
    const items = (list2 || []).map((i) => ({ severity: i.severity, message: i.message, subject: i.ruleId && byId.has(i.ruleId) ? '« ' + ruleLabel(byId.get(i.ruleId)) + ' »' : 'Destinataires' }));
    issuesBox.replaceChildren(items.length ? h('section', { class: 'card stack rules-issues', 'aria-labelledby': 'rules-issues-title' }, h('h2', { id: 'rules-issues-title', text: 'À vérifier' }), issuesList(items)) : '');
  }

  draw();
  drawOrderPanel();
  const signatureSection = h('section', { class: 'rules-section', id: 'signatures', 'aria-labelledby': 'signatures-title' },
    h('div', { class: 'section-head' },
      h('div', {}, h('h2', { id: 'signatures-title', text: 'Signature de chacun' }),
        h('p', { class: 'muted small-text', text: 'Lue de haut en bas : la première ligne qui concerne une personne décide de sa signature.' })),
      h('div', { class: 'row' }, orderButton, contextLink({ href: '#/result', text: 'Voir la signature de chaque personne', className: 'btn-link', attrs: { id: 'rules-result' } }))),
    orderPanel, list);
  main.replaceChildren(h('div', { class: 'dest-screen stack' },
    pageHeader({
      title: 'Destinataires et périodes',
      description: 'Qui reçoit quelle signature, quelles bannières, et quand.',
      actions: [h('a', { class: 'btn-link primary', id: 'rule-new', href: '#/rules?nouvelle=1' }, icon('plus'), h('span', { text: 'Choisir qui reçoit une signature' }))],
      help: [
        'Chaque ligne se lit comme une phrase. « Signature de chacun » est lue de haut en bas : pour chaque personne, la première ligne qui la concerne (et dont elle n\'est pas exclue) décide de sa signature. Gardez « tout le personnel » tout en bas : c\'est la ligne par défaut.',
        'Les bannières s\'ajoutent sous la signature de chacun, sans la remplacer. Une campagne (bannière ou signature avec des dates) a sa fiche : ce qu\'une personne recevra avant, pendant et après, et les actions Modifier, Prolonger, Dupliquer, Arrêter.',
        'Dates incluses : le lendemain du dernier jour, chacun retrouve sa signature habituelle tout seul.',
        'Enregistrer n\'envoie rien : les lignes « Prête à envoyer » partent au prochain envoi aux PC ; les brouillons ne partent jamais tant que vous ne les envoyez pas vous-même.',
      ],
    }),
    doneBox, status, issuesBox, signatureSection, bannerSection, draftSection, live));
  refreshSummary();
  if (recent) {
    const li = main.querySelector('[data-rule-id="' + CSS.escape(recent) + '"]');
    if (li) { li.scrollIntoView({ block: 'center' }); }
    const focus = doneBox && doneBox.querySelector('button, a');
    if (focus) focus.focus({ preventScroll: true });
    history.replaceState(null, '', '#/rules');
  }
}

// Message après enregistrement : où retrouver le travail, et l'envoi aux PC proposé (jamais déclenché tout seul).
function recentNotice(id) {
  const rule = id && state.rules.find((r) => r.id === id);
  if (!rule) return null;
  const sentence = ruleSentence(rule, { tag: 'span', className: 'done-sentence' });
  if (rule.draft) {
    return h('div', { class: 'done-box info-box', id: 'rules-done', role: 'status' },
      h('p', {}, h('strong', { text: 'Brouillon enregistré. ' }), sentence),
      h('p', { text: 'Il est gardé pour plus tard dans la rubrique « Brouillons » ci-dessous, et dans l\'accueil (rubrique « En cours »). Rien n\'est envoyé aux PC.' }),
      h('div', { class: 'row' }, h('a', { class: 'btn-link', href: editHref(rule), text: 'Reprendre le brouillon' })));
  }
  return h('div', { class: 'done-box ok-box', id: 'rules-done', role: 'status' },
    h('p', {}, h('strong', { text: 'Enregistrée, prête à envoyer. ' }), sentence),
    h('p', { text: 'Elle partira au prochain envoi aux PC. Rien n\'est encore envoyé : envoyez-la quand vous êtes prêt, puis suivez l\'envoi dans « Envois aux PC ».' }),
    h('div', { class: 'row' },
      h('button', { type: 'button', id: 'rules-done-send', onclick: () => publishNow({ highlight: { rules: [rule.id] } }) }, icon('send'), h('span', { text: 'Envoyer aux PC' })),
      isCampaign(rule) ? contextLink({ href: '#/campagne/' + encodeURIComponent(rule.id), text: 'Voir la fiche de la campagne', className: 'btn-link' }) : null));
}

// =====================================================================================================================
// FORMULAIRE « CHOISIR QUI REÇOIT UNE SIGNATURE »
// =====================================================================================================================

async function renderForm(main, params) {
  const today = isoToday();
  const editingId = params.get('regle') || null;
  let original = editingId ? state.rules.find((r) => r.id === editingId) : null;
  const back = h('a', { href: '#/rules', class: 'back-link-inline', text: '← Destinataires et périodes' });
  if (editingId && !original) {
    main.replaceChildren(h('div', { class: 'stack dest-screen' }, back, h('h1', { text: 'Introuvable' }),
      h('p', { class: 'muted', text: 'Cette ligne a peut-être été supprimée (par un collègue ?).' }), h('a', { class: 'btn-link', href: '#/rules', text: 'Voir Destinataires et périodes' })));
    return;
  }
  if (original && isAddition(original)) {
    main.replaceChildren(h('div', { class: 'stack dest-screen' }, back, h('h1', { text: ruleLabel(original) }),
      ruleSentence(original),
      h('p', { class: 'info-box', text: 'C\'est une bannière ajoutée sous la signature : elle se modifie dans l\'assistant « Ajouter une bannière ».' }),
      h('div', { class: 'row' }, h('a', { class: 'btn-link primary', href: editHref(original), text: 'Modifier la bannière' }), h('a', { class: 'btn-link', href: '#/campagne/' + encodeURIComponent(original.id), text: 'Voir sa fiche' }))));
    return;
  }
  const me = await currentUserId();
  const banners = bannerTemplateIds();
  const copyOf = !original && params.get('copie') ? state.rules.find((r) => r.id === params.get('copie') && !isAddition(r)) : null;
  const presetTemplate = params.get('modele');
  const presetIsBanner = presetTemplate && banners.has(presetTemplate);
  const others = () => liveSignatureRules().filter((r) => !original || r.id !== original.id);
  const defaultPosition = () => {
    const list = others();
    for (let i = list.length - 1; i >= 0; i--) if (targetsOf(list[i]).some((t) => t.kind === 'All') && list[i].enabled !== false && !list[i].validFrom && !list[i].validUntil) return i;
    return list.length;
  };
  const positionOf = (rule) => { const list = others(); const i = list.findIndex((x) => byPriority(rule, x) < 0); return i < 0 ? list.length : i; };

  let draft = original ? clone(original)
    : copyOf ? { ...clone(copyOf), id: '', name: 'Copie de ' + ruleLabel(copyOf), draft: false, enabled: true }
      : {
        id: '', name: '', priority: 0, enabled: true, target: { kind: 'All' }, alsoTargets: null, exclusions: [], action: 'ApplyTemplate',
        templateId: presetTemplate && !presetIsBanner && state.templates.some((t) => t.id === presetTemplate) ? presetTemplate : null, lock: 'Enforced', validFrom: null, validUntil: null,
      };
  let position = original ? positionOf(original) : copyOf ? Math.min(positionOf(copyOf), others().length) : defaultPosition();
  const originalPosition = position;
  let nameTouched = Boolean(original || copyOf);
  let periodValid = true;
  let snapshot = '';
  let ready = false;
  const takeSnapshot = () => JSON.stringify({ draft, position });
  const dirty = () => takeSnapshot() !== snapshot;
  const fullList = () => { const list = others().map((r) => r); list.splice(position, 0, asLive(draft)); return list; };
  const isDraftWork = () => !original || Boolean(original.draft);

  // ---------- éléments ----------
  const errorBox = h('div', { class: 'error-box', role: 'alert', id: 'rule-form-error', hidden: true, tabindex: '-1' });
  const sentenceBox = h('div', { id: 'rule-sentence' });
  const problemsBox = h('div', { id: 'rule-problems' });
  const coverageBox = h('div', { id: 'rule-coverage', 'aria-live': 'polite' });
  const changesBox = h('div', { id: 'rule-changes' });
  const previewBox = h('div', { id: 'rule-preview', class: 'rule-preview' });
  const timelineBox = h('div', { id: 'rule-timeline' });
  const saveButton = h('button', { type: 'button', class: 'primary', id: 'rule-save' }, icon('check'), h('span', { text: original && !original.draft ? 'Enregistrer les modifications' : 'Enregistrer' }));
  const draftButton = h('button', { type: 'button', id: 'rule-save-draft' }, icon('draft'), h('span', { text: 'Enregistrer pour plus tard' }));
  const fieldErrors = {};
  const fieldError = (key) => (fieldErrors[key] = h('p', { class: 'field-error', id: 'err-' + key, role: 'alert', hidden: true }));

  // ---------- étape 1 : quelle signature ? ----------
  const sigFilter = state.templates.length > 8 ? h('input', { type: 'search', placeholder: 'Rechercher une signature…', 'aria-label': 'Rechercher une signature', class: 'sig-filter' }) : null;
  const sigList = h('div', { class: 'sig-choices', role: 'radiogroup', 'aria-labelledby': 'step-sig-title', id: 'sig-choices' });
  const specialList = h('div', { class: 'sig-choices sig-special', role: 'radiogroup', 'aria-label': 'Autres choix' });
  const currentChoice = () => (draft.action === 'NoSignature' ? 'none' : draft.action === 'KeepPersonal' ? 'personal' : draft.templateId ? 't:' + draft.templateId : '');
  const choice = (value, label, hint) => {
    const id = 'sig-' + value.replace(/[^a-z0-9-]/gi, '_');
    const input = h('input', { type: 'radio', name: 'rule-signature', value, checked: currentChoice() === value, id });
    input.addEventListener('change', () => {
      if (value === 'none') { draft.action = 'NoSignature'; draft.templateId = null; } else if (value === 'personal') { draft.action = 'KeepPersonal'; draft.templateId = null; } else { draft.action = 'ApplyTemplate'; draft.templateId = value.slice(2); }
      changed();
    });
    return h('label', { class: 'sig-choice' + (currentChoice() === value ? ' checked' : '') + (value.startsWith('t:') ? '' : ' sig-choice-special'), for: id }, input,
      h('span', { class: 'choice-text' }, h('strong', { text: label }), hint ? h('span', { class: 'muted small-text', text: hint }) : null));
  };
  function drawSignatures() {
    const fold = (t) => String(t || '').normalize('NFD').replace(/[̀-ͯ]/g, '').toLowerCase();
    const f = sigFilter ? fold(sigFilter.value) : '';
    const templates = [...state.templates].filter((t) => !banners.has(t.id) || draft.templateId === t.id)
      .sort((a, b) => String(a.name).localeCompare(String(b.name), 'fr')).filter((t) => !f || fold(t.name).includes(f));
    sigList.replaceChildren(...templates.map((t) => choice('t:' + t.id, t.name)));
    if (!templates.length) sigList.replaceChildren(h('p', { class: 'muted small-text', text: f ? 'Aucune signature ne correspond.' : 'Aucune signature de l\'organisation : créez-en une dans « Signatures et bannières ».' }));
    specialList.replaceChildren(
      choice('personal', 'Chacun garde sa propre signature', 'Celle écrite dans Outlook ; les bannières s\'ajoutent dessous.'),
      choice('none', 'Aucune signature', 'Comptes techniques, envois automatiques : rien, pas même une bannière.'));
  }
  if (sigFilter) sigFilter.addEventListener('input', drawSignatures);
  const templateLink = h('p', { class: 'small-text', id: 'template-link' });
  const drawTemplateLink = () => templateLink.replaceChildren(draft.action === 'ApplyTemplate' && draft.templateId
    ? contextLink({ href: '#/templates/' + encodeURIComponent(draft.templateId), text: 'Voir ou modifier la signature « ' + templateName(draft.templateId) + ' »' }) : '');

  // ---------- étape 2 : pour qui (et sauf qui) ----------
  const audienceBox = h('div', { id: 'audience-box' });
  let audience = null;
  function mountAudience({ startWithGroups = false } = {}) {
    audience = audiencePicker({
      value: { target: draft.target, alsoTargets: draft.alsoTargets, exclusions: draft.exclusions },
      idPrefix: 'target',
      onChange: (v) => { draft.target = v.target; draft.alsoTargets = v.alsoTargets; draft.exclusions = v.exclusions; if (ready) changed(); },
    });
    audienceBox.replaceChildren(audience);
    // Nouvelle ligne : on part sur « Un ou plusieurs groupes », le cas le plus fréquent (rien n'est encore choisi).
    if (startWithGroups) { const radio = audience.querySelector('#target-groups'); if (radio) { radio.checked = true; radio.dispatchEvent(new Event('change')); } }
  }
  // Adresse précise absente de Personnes et services (alias, boîte partagée) : ajoutée aux destinataires ou aux exceptions.
  const addressInput = h('input', { type: 'email', id: 'target-address-input', placeholder: 'adresse@exemple.fr', autocomplete: 'off' });
  const addressError = h('p', { class: 'field-error', role: 'alert', hidden: true });
  const addAddress = (asException) => {
    const value = addressInput.value.trim().toLowerCase();
    if (!/^[^@\s<>"]+@[^@\s<>"]+\.[^@\s<>"]+$/.test(value)) { addressError.textContent = 'Adresse e-mail incomplète.'; addressError.hidden = false; addressInput.focus(); return; }
    addressError.hidden = true;
    const v = audience.getValue();
    if (asException) {
      draft.exclusions = [...(v.exclusions || []), { kind: 'User', value }];
    } else {
      const list = targetsOf(v).filter((t) => t.kind !== 'All' && t.value);
      list.push({ kind: 'User', value });
      draft.target = list[0]; draft.alsoTargets = list.length > 1 ? list.slice(1) : null; draft.exclusions = v.exclusions || [];
    }
    addressInput.value = '';
    mountAudience();
    changed();
    addressInput.focus();
  };
  const addressFold = h('details', { class: 'fold address-fold', id: 'target-address' },
    h('summary', { text: 'Une adresse qui n\'est pas dans Personnes et services ?' }),
    h('div', { class: 'stack' },
      h('label', { for: 'target-address-input', class: 'small-text', text: 'Adresse précise (alias, boîte partagée…)' }),
      h('div', { class: 'row' }, addressInput,
        h('button', { type: 'button', class: 'small', id: 'target-address-add', text: 'L\'ajouter aux destinataires', onclick: () => addAddress(false) }),
        h('button', { type: 'button', class: 'small', id: 'target-address-except', text: 'L\'ajouter aux exceptions', onclick: () => addAddress(true) })),
      addressError));

  // ---------- étape 3 : quand ? ----------
  const checkButton = h('button', { type: 'button', id: 'check-dates', class: 'small', text: 'Voir avant, pendant et après', title: 'Ce que reçoivent les personnes concernées la veille du début, le premier jour et le lendemain de la fin', onclick: () => runTimeline() });
  const period = periodPicker({
    validFrom: draft.validFrom, validUntil: draft.validUntil, idPrefix: 'rule',
    onChange: (v) => { draft.validFrom = v.validFrom; draft.validUntil = v.validUntil; periodValid = v.valid; if (ready) changed(); },
  });

  async function runTimeline() {
    const problems = validate(false);
    if (problems.length) { showProblems(problems, true); return; }
    const dates = checkDates(draft.validFrom, draft.validUntil, today);
    timelineBox.replaceChildren(h('p', { class: 'muted', text: 'Vérification en cours…' }));
    const t = await timelineFor(fullList(), position, dates.map((d) => d.date));
    timelineBox.replaceChildren(h('h3', { class: 'small-title', tabindex: '-1', id: 'timeline-title', text: 'Ce que reçoivent les personnes concernées avant, pendant et après' }), timelineView(t, dates));
    const title = timelineBox.querySelector('#timeline-title');
    if (title) title.focus();
  }

  // ---------- étape 4 : nom ; plus d'options (place dans la liste, modifiable par la personne) ----------
  const nameInput = h('input', { type: 'text', id: 'rule-name', maxlength: '200', value: draft.name || '' });
  nameInput.addEventListener('input', () => { nameTouched = true; draft.name = nameInput.value; changed(); });
  const positionSelect = h('select', { id: 'rule-position' });
  function drawPositions() {
    const list = others();
    positionSelect.replaceChildren(...Array.from({ length: list.length + 1 }, (_, i) => h('option', {
      value: String(i), text: i === 0 ? '1 — en haut de la liste' : (i + 1) + ' — après « ' + ruleLabel(list[i - 1]) + ' »',
    })));
    positionSelect.value = String(position);
  }
  positionSelect.addEventListener('change', () => { position = Number(positionSelect.value); changed(); });
  const lockBox = h('div', { class: 'stack', role: 'radiogroup', 'aria-labelledby': 'lock-title', id: 'lock-box' });
  function drawLock() {
    lockBox.replaceChildren(h('p', { class: 'small-title', id: 'lock-title', text: 'Modifiable par la personne ?' }),
      ...[['Enforced', 'Non (recommandé)', 'La personne ne peut ni la modifier ni en choisir une autre.'], ['FillOnly', 'Oui', 'La signature est proposée dans Outlook ; la personne peut la changer.']].map(([value, label, hint]) => {
        const input = h('input', { type: 'radio', name: 'rule-lock', value, id: 'lock-' + value, checked: (draft.lock || 'Enforced') === value });
        input.addEventListener('change', () => { draft.lock = value; changed(); });
        return h('label', { class: 'sig-choice', for: input.id }, input, h('span', { class: 'choice-text' }, h('strong', { text: label }), h('span', { class: 'muted small-text', text: hint })));
      }));
  }
  const advancedSummary = h('span', { class: 'advanced-values' });
  const drawAdvancedSummary = () => {
    advancedSummary.textContent = ' : ' + (position + 1) + 'e de la liste' + (draft.action === 'ApplyTemplate' ? ', modifiable par la personne : ' + ((draft.lock || 'Enforced') === 'Enforced' ? 'non' : 'oui') : '');
  };

  // ---------- validation ----------
  // full : tout ce qu'il faut pour « Enregistrer » ; sinon (brouillon) seules les dates incohérentes bloquent.
  function validate(full = true) {
    const problems = [];
    if (full && draft.action === 'ApplyTemplate' && !draft.templateId) problems.push({ key: 'signature', step: 'step-sig', message: 'Choisissez la signature (étape 1).' });
    const targets = targetsOf(draft);
    if (full && !targets.some((t) => t.kind === 'All') && !targets.some((t) => t.value)) problems.push({ key: 'target', step: 'step-who', message: 'Choisissez au moins un groupe ou une personne (étape 2).' });
    if (!periodValid) problems.push({ key: 'period', step: 'step-when', message: draft.validFrom && draft.validUntil && draft.validUntil < draft.validFrom ? 'Le dernier jour doit être après le premier jour (étape 3).' : 'Indiquez le premier ou le dernier jour de la période (étape 3).' });
    return problems;
  }

  function showProblems(problems, focus) {
    for (const el of Object.values(fieldErrors)) { el.hidden = true; el.textContent = ''; }
    problemsBox.replaceChildren(problems.length ? h('div', { class: 'warning-box stack' },
      h('p', {}, h('strong', { text: 'À compléter avant d\'enregistrer :' })),
      h('ul', { class: 'problem-list' }, problems.map((p) => h('li', {}, h('button', { type: 'button', class: 'link-button', text: p.message, onclick: () => goToStep(p) }))))) : '');
    for (const p of problems) {
      const el = fieldErrors[p.key];
      if (el && el.isConnected) { el.textContent = p.message; el.hidden = false; }
    }
    if (focus && problems.length) goToStep(problems[0]);
  }

  function goToStep(p) {
    const section = document.getElementById(p.step);
    if (!section) return;
    section.scrollIntoView({ block: 'start' });
    const target = section.querySelector('input:not([type=hidden]):not([disabled]), select, button');
    (target || section).focus({ preventScroll: true });
  }

  // ---------- vérification (calculée sur la saisie) ----------
  function referenceDate() {
    if (draft.validFrom && draft.validFrom > today) return { date: draft.validFrom, label: 'le ' + dayTextAuto(draft.validFrom) + ' (premier jour)' };
    if (draft.validUntil && draft.validUntil < today) return { date: draft.validUntil, label: 'le ' + dayTextAuto(draft.validUntil) + ' (dernier jour, période terminée)' };
    return { date: today, label: 'dès l\'envoi aux PC' };
  }

  const templateCache = new Map();
  async function drawPreview(personId, personLabel) {
    if (draft.action === 'NoSignature') { previewBox.replaceChildren(h('p', { class: 'muted small-text', text: 'Aucune signature : rien n\'est ajouté, pas même une bannière.' })); return; }
    const caption = (text) => h('p', { class: 'preview-legend small-text muted' }, icon('info'), h('span', { text }));
    if (draft.action === 'KeepPersonal') {
      previewBox.replaceChildren(h('h3', { class: 'small-title', text: 'Aperçu' }), previewFrame(personalExampleHtml({ name: personLabel })), caption('Exemple : la vraie signature de chacun, écrite dans Outlook, est gardée telle quelle.'));
      return;
    }
    if (!draft.templateId) { previewBox.replaceChildren(); return; }
    const id = draft.templateId;
    if (!templateCache.has(id)) { const t = await api('GET', '/api/templates/' + encodeURIComponent(id)); templateCache.set(id, t.ok ? t.data : null); }
    const template = templateCache.get(id);
    if (!template || draft.templateId !== id) return;
    const r = await api('POST', '/api/preview', { template, personId });
    if (draft.templateId !== id) return;
    previewBox.replaceChildren(h('h3', { class: 'small-title', text: 'Aperçu' + (personLabel ? ' pour ' + personLabel : '') }),
      r.ok && r.data && r.data.ok ? previewFrame(r.data.html) : h('p', { class: 'muted small-text', text: 'Aperçu indisponible : cette signature contient une erreur.' }));
  }

  let verifyToken = 0;
  const verify = debounce(async () => {
    const token = ++verifyToken;
    const blocking = validate(true);
    if (blocking.length) {
      coverageBox.replaceChildren(h('p', { class: 'muted', text: 'Complétez les étapes pour voir qui recevra cette signature.' }));
      changesBox.replaceChildren();
      drawPreview(null, null);
      return;
    }
    coverageBox.replaceChildren(h('p', { class: 'muted', text: 'Calcul en cours…' }));
    const ref = referenceDate();
    const list = fullList();
    const showChanges = !original || original.draft || dirty();
    const before = liveSignatureRules();
    const [c, diff] = await Promise.all([coverageFor(list, position, ref.date), showChanges ? compareRules(before, list) : null]);
    if (token !== verifyToken) return;
    coverageBox.replaceChildren(gapView(c, draft, { dateLabel: ref.label, signature: templateName(draft.templateId), savedId: original && !original.draft && !dirty() ? original.id : null, date: ref.date }));
    changesBox.replaceChildren(showChanges ? changesView(diff, {
      fold: true,
      lead: original && !original.draft ? 'Avec ces modifications : ' : 'Une fois envoyée aux PC : ',
      empty: original && !original.draft ? 'Avec ces modifications, personne ne change de signature.' : 'Personne ne change de signature (une ligne plus haut les concerne déjà toutes ?).',
    }) : '');
    const first = !c.error && c.applied && c.applied[0];
    drawPreview(first ? first.id : null, first ? first.name : null);
  }, 350);

  function changed() {
    if (!nameTouched) { draft.name = autoName(draft); nameInput.value = draft.name; }
    sentenceBox.replaceChildren(ruleSentence(draft, { className: 'assign-sentence rule-sentence big' }));
    drawTemplateLink();
    drawAdvancedSummary();
    lockBox.hidden = draft.action !== 'ApplyTemplate';
    main.querySelectorAll('.sig-choice').forEach((label) => { const input = label.querySelector('input'); if (input) label.classList.toggle('checked', input.checked); });
    if (problemsBox.childElementCount) showProblems(validate(true), false);
    if (dirty()) document.body.dataset.unsaved = '1'; else delete document.body.dataset.unsaved;
    timelineBox.replaceChildren();
    checkButton.hidden = !draft.validFrom && !draft.validUntil;
    verify();
  }

  // ---------- enregistrement : une ligne à la fois ----------
  // Priorité envoyée : celle de la place choisie (la console décale les suivantes) ; inchangée si la place n'a pas changé.
  function priorityFor() {
    if (original && position === originalPosition && original.priority > 0) return original.priority;
    const list = others();
    const prev = position > 0 ? list[position - 1].priority : 0;
    const next = position < list.length ? list[position].priority : null;
    if (next === null) return prev + 10;
    if (next - prev >= 2) return prev + Math.floor((next - prev) / 2);
    return next;
  }

  // Un collègue a-t-il modifié ou supprimé cette ligne depuis l'ouverture du formulaire ?
  async function colleagueCheck() {
    if (!original) return { ok: true };
    const r = await api('GET', '/api/rules');
    if (!r.ok || !r.data) return { ok: true };
    const now = (r.data.rules || []).find((x) => x.id === original.id);
    if (!now) {
      original = null;
      return { ok: false, message: 'Cette ligne a été supprimée entre-temps (par un collègue ?). Votre saisie est conservée : enregistrez de nouveau pour la recréer.' };
    }
    const same = (a) => JSON.stringify({ ...a, priority: 0, name: String(a.name || '').trim() });
    if (same(now) === same(original)) return { ok: true };
    const by = stampText((r.data.stamps || {})[original.id], { currentUserId: me, verb: 'modifiée' });
    const choice = await choiceDialog({
      title: 'Un collègue a modifié cette ligne entre-temps',
      message: ['« ' + ruleLabel(now) + ' » a été ' + (by || 'modifiée') + ' depuis que vous l\'avez ouverte.', 'Enregistrer votre version remplacera la sienne. Vous pouvez aussi rouvrir la ligne pour voir sa version (votre saisie sera perdue).'],
      choices: [{ value: 'reload', label: 'Voir sa version' }, { value: 'mine', label: 'Enregistrer ma version', kind: 'primary' }],
    });
    if (choice === 'mine') return { ok: true };
    if (choice === 'reload') { snapshot = takeSnapshot(); delete document.body.dataset.unsaved; await loadAll(); await renderForm(main, params); return { ok: false, silent: true }; }
    return { ok: false, silent: true };
  }

  async function save({ asDraft }) {
    errorBox.hidden = true;
    const problems = validate(!asDraft);
    if (problems.length) {
      showProblems(problems, true);
      return { ok: false, message: 'Saisie incomplète : ' + problems.map((p) => p.message).join(' ') };
    }
    const check = await colleagueCheck();
    if (!check.ok) {
      if (check.message) { errorBox.replaceChildren(h('p', { text: check.message })); errorBox.hidden = false; errorBox.focus(); }
      return { ok: false, message: check.message || 'Enregistrement annulé.' };
    }
    const rule = { ...clone(draft), draft: Boolean(asDraft), priority: priorityFor(), name: String(draft.name || '').trim() || autoName(draft) };
    if (rule.action !== 'ApplyTemplate') rule.templateId = null;
    if (!rule.alsoTargets || !rule.alsoTargets.length) delete rule.alsoTargets;
    saveButton.disabled = true; draftButton.disabled = true;
    const id = original ? original.id : 'nouvelle';
    const r = await api('PUT', '/api/rules/' + encodeURIComponent(id), rule);
    saveButton.disabled = false; draftButton.disabled = false;
    if (!r.ok || !r.data || !r.data.rule) {
      const message = (r.data && r.data.message) || 'la console n\'a pas pu enregistrer (erreur ' + r.status + ')';
      errorBox.replaceChildren(h('p', {}, h('strong', { text: 'Non enregistré : ' }), message + '. Votre saisie est conservée : vérifiez-la, puis cliquez de nouveau sur « ' + (asDraft ? 'Enregistrer pour plus tard' : 'Enregistrer') + ' ».'));
      errorBox.hidden = false;
      errorBox.focus();
      return { ok: false, message: 'Non enregistré : ' + message + '. Votre saisie est conservée.' };
    }
    const saved = r.data.rule;
    snapshot = takeSnapshot();
    delete document.body.dataset.unsaved;
    original = saved;
    await refreshStatus();
    return { ok: true, id: saved.id, draft: saved.draft };
  }

  // Quitter avec une saisie non enregistrée : « Enregistrer et continuer » la garde en brouillon (rien n'est envoyé),
  // sauf une ligne déjà prête ou envoyée, qui reste prête.
  setLeaveGuard(() => (dirty()
    ? '« ' + (String(draft.name || '').trim() || 'Nouvelle ligne') + ' » n\'est pas enregistrée.' + (isDraftWork() ? ' « Enregistrer et continuer » la garde comme brouillon : rien n\'est envoyé aux PC.' : '')
    : null), { save: () => save({ asDraft: isDraftWork() }) });

  saveButton.addEventListener('click', async () => {
    const r = await save({ asDraft: false });
    if (r.ok) location.hash = '#/rules?enregistree=' + encodeURIComponent(r.id);
  });
  draftButton.addEventListener('click', async () => {
    const r = await save({ asDraft: true });
    if (r.ok) location.hash = '#/rules?enregistree=' + encodeURIComponent(r.id);
  });

  async function removeFromForm() {
    const result = await deleteRule(original);
    if (!result || !result.ok) return;
    snapshot = takeSnapshot();
    delete document.body.dataset.unsaved;
    location.hash = '#/rules';
  }

  // ---------- mise en page : une carte, quatre étapes ; la vérification à droite (dessous sur tablette) ----------
  const step = (id, number, title, ...content) => h('section', { class: 'stack form-step', id, 'aria-labelledby': id + '-title', tabindex: '-1' },
    h('h2', { id: id + '-title' }, h('span', { class: 'step-number', 'aria-hidden': 'true', text: String(number) }), h('span', { text: title })),
    ...content);

  drawSignatures();
  mountAudience({ startWithGroups: !original && !copyOf });
  drawPositions();
  drawLock();

  const st = original ? ruleState(original, state.ruleStates[original.id], today) : null;
  const stamp = original ? stampText(state.ruleStamps[original.id], { currentUserId: me, verb: original.draft ? 'préparé' : 'modifiée' }) : '';
  const title = original ? (original.draft ? 'Reprendre le brouillon « ' + ruleLabel(original) + ' »' : 'Modifier « ' + ruleLabel(original) + ' »') : 'Choisir qui reçoit une signature';
  main.replaceChildren(h('div', { class: 'dest-screen stack rule-form' },
    h('div', { class: 'page-head' },
      h('div', { class: 'page-head-text' }, back, h('h1', { text: title }),
        original ? h('p', { class: 'muted small-text form-state' }, stateBadge(st), stamp ? ' ' + stamp.charAt(0).toUpperCase() + stamp.slice(1) + '.' : null) : null,
        helpTip([
          'La vérification (à droite, ou sous le formulaire sur tablette) est calculée sur votre saisie : rien n\'est enregistré avant d\'avoir cliqué sur un bouton « Enregistrer », et rien n\'est envoyé aux PC avant « Envoyer aux PC ».',
          '« Enregistrer pour plus tard » garde un brouillon : il n\'est jamais envoyé, même quand un collègue envoie ses changements. « Enregistrer » la rend prête : elle partira au prochain envoi aux PC.',
          'Dates : le premier et le dernier jour sont inclus. Le lendemain du dernier jour, chacun retrouve sa signature habituelle tout seul.',
          'Exceptions : une personne exclue n\'est pas concernée ; c\'est la ligne suivante de la liste qui décide pour elle.',
          'Place dans la liste (« Plus d\'options ») : si une personne est concernée par plusieurs lignes, c\'est la plus haute qui décide.',
        ]))),
    presetIsBanner ? h('p', { class: 'info-box', id: 'rule-banner-note' }, '« ' + templateName(presetTemplate) + ' » est une bannière : elle s\'ajoute sous la signature de chacun. ', h('a', { href: '#/banniere', text: 'Ajouter une bannière' }), '.') : null,
    errorBox,
    h('div', { class: 'rule-form-layout' },
      h('div', { class: 'stack rule-form-main' },
        h('div', { class: 'card rule-form-steps' },
          step('step-sig', 1, 'Quelle signature ?', sigFilter, sigList, specialList, fieldError('signature'), templateLink),
          step('step-who', 2, 'Pour qui ?', audienceBox, fieldError('target'), addressFold),
          step('step-when', 3, 'Quand ?', period, fieldError('period'), h('div', { class: 'row' }, checkButton), timelineBox),
          step('step-name', 4, 'Nom',
            h('div', { class: 'field' }, h('label', { for: 'rule-name', class: 'sr-only', text: 'Nom (pour vous y retrouver)' }), nameInput,
              h('p', { class: 'field-help', text: 'Pour vous y retrouver ; proposé automatiquement.' })),
            h('details', { class: 'advanced' }, h('summary', {}, h('span', { text: 'Plus d\'options' }), advancedSummary),
              h('div', { class: 'stack advanced-body' },
                h('div', { class: 'field' }, h('label', { for: 'rule-position', text: 'Place dans la liste « Signature de chacun »' }), positionSelect),
                lockBox)))),
        h('div', { class: 'form-actions-block' },
          h('div', { class: 'row form-actions' },
            original ? h('button', { type: 'button', class: 'ghost form-delete', id: 'rule-delete', text: original.draft ? 'Supprimer le brouillon' : 'Supprimer', onclick: removeFromForm }) : null,
            h('a', { class: 'btn-link', href: '#/rules', text: 'Annuler' }),
            isDraftWork() ? draftButton : null,
            saveButton),
          h('p', { class: 'small-text muted save-hint', id: 'save-hint', text: isDraftWork()
            ? '« Enregistrer pour plus tard » : brouillon, rien n\'est envoyé. « Enregistrer » : prête, elle partira au prochain envoi aux PC — que vous déclenchez vous-même.'
            : 'Les modifications partiront au prochain envoi aux PC — que vous déclenchez vous-même.' }))),
      h('aside', { class: 'card stack rule-check', 'aria-labelledby': 'check-title' },
        h('h2', { id: 'check-title', text: 'Vérification' }),
        sentenceBox, problemsBox, coverageBox, changesBox, previewBox))));
  ready = true;
  changed();
  snapshot = takeSnapshot(); // le nom proposé automatiquement ne compte pas comme une modification
  delete document.body.dataset.unsaved;
  const focusTarget = presetTemplate && !original ? document.getElementById('target-groups') : main.querySelector('h1');
  if (focusTarget) focusTarget.focus({ preventScroll: true });
}

