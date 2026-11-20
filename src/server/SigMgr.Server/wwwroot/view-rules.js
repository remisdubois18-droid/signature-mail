// ---------- vue : affectations (qui reçoit quelle signature, et quand) ----------
// Au repos : une liste lisible, une ligne = une phrase + le nombre de bénéficiaires + « Modifier » + « ⋯ ». L'ordre de la
// liste EST la priorité (la première affectation qui concerne une personne décide) : poignées et flèches n'apparaissent
// qu'en mode « Changer l'ordre », qui montre qui change de signature avant de valider.
// Créer / modifier : formulaire guidé (signature, population, période, exceptions, nom ; priorité et verrouillage dans
// « Réglages avancés ») avec vérification calculée par la console sur le brouillon (résumé d'abord, listes de noms repliées).
// Les règles métier ne changent pas : ordre d'évaluation, dates incluses, exceptions, verrouillage (voir docs/chantiers/ux-affectations.md
// et docs/chantiers/simple-affectations.md).
import {
  state, h, api, icon, notify, issuesList, personName, refreshStatus, debounce, isoToday,
  setLeaveGuard, contextLink, goWithReturn, confirmDialog, badge, emptyState, pageHeader, helpTip,
} from './core.js';
import {
  sentence, stateOf, STATE_LABELS, plural, ruleLabel, templateName, autoName, personByKey, addDays, dayTextAuto,
} from './ui-affectations-text.js';
import { picker, fold } from './ui-affectations-picker.js';
import { renumbered, coverageFor, gapView, compareRules, changesView, timelineFor, timelineView } from './ui-affectations-checks.js';

const clone = (r) => ({ ...r, target: { ...(r.target || { kind: 'All' }) }, exclusions: (r.exclusions || []).map((e) => ({ ...e })) });
const sorted = (rules) => rules.map(clone).sort((a, b) => (a.priority - b.priority) || String(a.id).localeCompare(String(b.id)));

export async function renderRules(main, detail, params) {
  const p = params || new URLSearchParams();
  if (p.get('regle') || p.get('nouvelle')) return renderForm(main, p);
  return renderList(main, p);
}

// Groupes de l'annuaire avec le nombre de personnes actives.
function groupCounts() {
  const counts = new Map();
  for (const person of state.directory) {
    if (person.enabled === false) continue;
    for (const g of person.groups || []) counts.set(g, (counts.get(g) || 0) + 1);
  }
  return [...counts].sort((a, b) => a[0].localeCompare(b[0], 'fr'));
}

const KIND_LABEL = { SharedMailbox: 'boîte partagée', Service: 'compte technique' };

function searchPeople(q) {
  const f = fold(q);
  return state.directory
    .filter((person) => !f || fold(personName(person) + ' ' + person.email).includes(f))
    .slice(0, 200)
    .map((person) => ({ value: person.email, label: personName(person), hint: person.email + (KIND_LABEL[person.kind] ? ' · ' + KIND_LABEL[person.kind] : '') + (person.enabled === false ? ' · désactivée' : ''), kind: 'User' }));
}

function searchGroups(q) {
  const f = fold(q);
  return groupCounts().filter(([g]) => !f || fold(g).includes(f)).map(([g, n]) => ({ value: g, label: g, hint: plural(n, 'personne', 'personnes'), kind: 'Group' }));
}

const looksLikeAddress = (q) => /^[^@\s<>"]+@[^@\s<>"]+\.[^@\s<>"]+$/.test(q);

// =====================================================================================================================
// LISTE
// =====================================================================================================================

async function renderList(main, params) {
  let saved = sorted(state.rules);
  let order = saved.slice();
  let summary = new Map(); // affectation (objet) → bilan
  let impact = null;
  let ordering = false; // mode « Changer l'ordre » : poignées et flèches visibles
  const today = isoToday();
  const recent = params.get('enregistree');
  const live = h('div', { class: 'sr-only', 'aria-live': 'polite', id: 'rules-live' });
  const list = h('ol', { class: 'assign-list', id: 'assign-list', 'aria-label': 'Affectations, de la plus prioritaire à la moins prioritaire' });
  const orderPanel = h('section', { class: 'card stack order-panel', id: 'order-panel', hidden: true, 'aria-labelledby': 'order-title', tabindex: '-1' });
  const issuesBox = h('div', { id: 'rules-issues' });
  const orderButton = h('button', { type: 'button', id: 'order-mode', text: 'Changer l\'ordre', onclick: () => startOrdering() });
  const newLink = h('a', { class: 'btn-link primary', id: 'rule-new', href: '#/rules?nouvelle=1' }, icon('plus'), h('span', { text: 'Nouvelle affectation' }));
  let dragged = null;

  const pendingOrder = () => order.length !== saved.length || order.some((r, i) => r !== saved[i]);

  setLeaveGuard(() => (pendingOrder() ? 'Le nouvel ordre des affectations n\'est pas enregistré.' : null), { save: () => validateOrder() });

  // ---------- mode « Changer l'ordre » ----------

  function startOrdering() {
    ordering = true;
    draw();
    drawOrderPanel();
    orderPanel.focus();
  }

  function stopOrdering() {
    ordering = false;
    order = saved.slice();
    impact = null;
    draw();
    drawOrderPanel();
    refreshSummary();
    orderButton.focus();
  }

  // focus : 'handle' (clavier sur la poignée), 'up' / 'down' (boutons) ou rien (glisser).
  function move(from, to, focus) {
    if (to < 0 || to >= order.length || from === to) return;
    const [rule] = order.splice(from, 1);
    order.splice(to, 0, rule);
    draw();
    live.textContent = '« ' + ruleLabel(rule) + ' » : priorité ' + (to + 1) + ' sur ' + order.length + '. Nouvel ordre non enregistré.';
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
    if (snapshot.some((r, i) => r !== order[i])) return; // l'ordre a encore changé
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
        h('p', { class: 'small-text', text: 'Faites glisser ⠿ ou utilisez ↑ ↓. La plus haute décide.' }),
        h('div', { class: 'row' }, h('button', { type: 'button', id: 'order-done', text: 'Terminer', onclick: stopOrdering })));
      return;
    }
    const validate = h('button', { type: 'button', class: 'primary', id: 'order-validate', text: 'Valider le nouvel ordre', disabled: !impact || Boolean(impact.error) || undefined, onclick: () => validateOrder() });
    orderPanel.replaceChildren(
      h('h2', { id: 'order-title', text: 'Nouvel ordre, pas encore enregistré' }),
      changesView(impact, { empty: 'Personne ne change de signature avec ce nouvel ordre.', title: (n) => plural(n, 'personne changera de signature', 'personnes changeront de signature') }),
      h('div', { class: 'row' },
        h('button', { type: 'button', text: 'Annuler', id: 'order-cancel', onclick: () => { stopOrdering(); live.textContent = 'Ordre d\'origine rétabli.'; } }),
        validate));
  }

  async function validateOrder() {
    const r = await api('PUT', '/api/rules', renumbered(order));
    if (!r.ok) {
      const message = (r.data && r.data.message) || 'Enregistrement impossible.';
      notify('Nouvel ordre non enregistré : ' + message, { kind: 'error' });
      return { ok: false, message: 'Nouvel ordre non enregistré : ' + message };
    }
    state.rules = r.data.rules;
    saved = sorted(state.rules);
    order = saved.slice();
    impact = null;
    ordering = false;
    delete document.body.dataset.unsaved;
    showIssues(r.data.issues);
    draw();
    drawOrderPanel();
    refreshSummary();
    if (orderButton.isConnected && !orderButton.hidden) orderButton.focus({ preventScroll: true });
    notify('Nouvel ordre enregistré. Il sera appliqué aux postes à la prochaine publication.', { kind: 'success' });
    await refreshStatus();
    return { ok: true };
  }

  // ---------- bilan par affectation (nombre de bénéficiaires) ----------

  const refreshSummary = debounce(async () => {
    const snapshot = order.slice();
    const r = await api('POST', '/api/rules/summary', { rules: renumbered(order), date: today });
    if (!r.ok || !Array.isArray(r.data) || snapshot.some((x, i) => x !== order[i])) return;
    summary = new Map(r.data.map((s) => [snapshot[s.index], s]));
    list.querySelectorAll('.assign-row').forEach((li, i) => {
      const old = li.querySelector('.assign-who-cell');
      if (old && order[i]) old.replaceWith(whoCell(order[i]));
    });
  }, 150);

  // « 42 bénéficiaires pendant la campagne » : ouvre « Qui reçoit quoi » filtré, à la date de référence.
  function whoCell(rule) {
    const s = summary.get(rule);
    if (!s) return h('div', { class: 'assign-who-cell' }, h('span', { class: 'muted small-text', text: 'calcul…' }));
    if (rule.enabled === false) return h('div', { class: 'assign-who-cell' }, h('span', { class: 'muted small-text', text: 'concernerait ' + plural(s.population, 'personne', 'personnes') }));
    const ref = s.referenceDate;
    const href = '#/result/rule:' + encodeURIComponent(rule.id) + (ref !== today ? '?date=' + ref : '');
    const text = rule.action === 'NoSignature' ? plural(s.applied, 'personne sans signature', 'personnes sans signature') : plural(s.applied, 'bénéficiaire', 'bénéficiaires');
    const when = s.state === 'upcoming' ? 'pendant la campagne' : s.state === 'ended' ? 'au dernier jour' : null;
    return h('div', { class: 'assign-who-cell' }, contextLink({
      href, text, className: 'assign-who', attrs: { 'data-count': String(s.applied), title: 'Voir ces personnes dans « Qui reçoit quoi »' },
      children: when ? [' ', h('span', { class: 'assign-when', text: when })] : [],
    }));
  }

  // Ligne secondaire : état, nom, exceptions, verrouillage (sans répéter la phrase ni la priorité). Le nom n'est montré
  // que s'il apporte quelque chose : « Direction » sous « Le groupe Direction reçoit… » serait un doublon.
  function subLine(rule, st, isDefault, sentenceText) {
    const label = STATE_LABELS[st];
    const items = [];
    const words = (t) => fold(t).split(/[^a-z0-9]+/).filter(Boolean);
    const said = new Set(words(sentenceText));
    const nameShown = !words(ruleLabel(rule)).every((w) => said.has(w));
    if (nameShown) items.push(h('span', { class: 'assign-name', text: ruleLabel(rule) }));
    const exceptions = (rule.exclusions || []).length;
    if (exceptions) items.push(h('span', { text: plural(exceptions, 'exception', 'exceptions') }));
    if (rule.lock === 'FillOnly') items.push(h('span', { text: 'modifiable par la personne' }));
    const pills = [
      label ? badge(label.text, label.kind) : null,
      isDefault ? h('span', { class: 'pill neutral', title: 'Pour toutes les personnes qu\'aucune affectation plus prioritaire ne concerne.', text: 'Par défaut' }) : null,
    ].filter(Boolean);
    return h('p', { class: 'assign-sub', hidden: !(pills.length || items.length) || undefined },
      pills,
      // Nom en doublon de la phrase : gardé dans la page (parcours, infobulle) mais pas affiché.
      nameShown ? null : h('span', { class: 'assign-name', hidden: true, text: ruleLabel(rule) }),
      items.map((item, i) => [i ? h('span', { class: 'sep', 'aria-hidden': 'true', text: ' · ' }) : null, item]).flat());
  }

  // ---------- lignes ----------

  function handleFor(rule, index) {
    const handle = h('button', {
      type: 'button', class: 'drag-handle', 'aria-label': 'Changer la priorité de « ' + ruleLabel(rule) + ' » (priorité ' + (index + 1) + ') : flèches haut et bas',
      title: 'Glisser pour changer la priorité, ou flèches haut/bas au clavier', text: '⠿',
    });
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

  function moreMenu(rule) {
    const item = (label, onclick, danger) => h('button', {
      type: 'button', role: 'menuitem', class: 'menu-item' + (danger ? ' danger' : ''), text: label,
      onclick: (e) => { e.target.closest('details').open = false; onclick(); },
    });
    const menu = h('details', { class: 'more-menu' },
      h('summary', { 'aria-label': 'Autres actions pour « ' + ruleLabel(rule) + ' »', title: 'Autres actions' }, h('span', { 'aria-hidden': 'true', text: '⋯' })),
      h('div', { class: 'menu-items', role: 'menu' },
        item('Dupliquer', () => goWithReturn('#/rules?nouvelle=1&copie=' + encodeURIComponent(rule.id))),
        item(rule.enabled === false ? 'Réactiver' : 'Désactiver', () => toggle(rule)),
        item('Supprimer', () => removeRule(rule), true)));
    menu.addEventListener('keydown', (e) => { if (e.key === 'Escape' && menu.open) { e.stopPropagation(); menu.open = false; menu.querySelector('summary').focus(); } });
    return menu;
  }

  function row(rule, index) {
    const st = stateOf(rule, today);
    const isDefault = rule.target.kind === 'All' && index === order.length - 1;
    const phrase = sentence(rule);
    const li = h('li', { class: 'assign-row state-' + st + (rule.id && rule.id === recent ? ' recent' : ''), 'data-rule-id': rule.id || '' },
      ordering ? handleFor(rule, index) : null,
      h('span', { class: 'assign-rank', 'aria-hidden': 'true', title: 'Priorité ' + (index + 1), text: String(index + 1) }),
      h('div', { class: 'assign-main', title: 'Affectation « ' + ruleLabel(rule) + ' »' }, phrase, subLine(rule, st, isDefault, phrase.textContent)),
      whoCell(rule),
      h('div', { class: 'assign-actions' }, ordering ? moveButtons(rule, index) : [
        h('a', { class: 'btn-link', href: '#/rules?regle=' + encodeURIComponent(rule.id), 'aria-label': 'Modifier « ' + ruleLabel(rule) + ' »' }, h('span', { text: 'Modifier' })),
        moreMenu(rule),
      ]));
    if (ordering) attachDrag(li, index);
    return li;
  }

  function draw() {
    newLink.hidden = !order.length;
    list.replaceChildren(...order.map(row));
    if (!order.length) {
      list.replaceChildren(h('li', {}, emptyState({
        icon: 'rules', text: 'Aucune affectation : personne ne reçoit de signature.',
        action: h('a', { class: 'btn-link primary', href: '#/rules?nouvelle=1' }, icon('plus'), h('span', { text: 'Nouvelle affectation' })),
      })));
    }
  }

  // ---------- actions immédiates (avec bilan) ----------

  async function saveWithImpact(after, { title, confirmLabel, danger, done }) {
    const result = await compareRules(saved, after);
    const ok = await confirmDialog({ title, message: 'Avant de confirmer, voici qui change de signature (rien n\'est envoyé aux postes avant la publication) :', details: changesView(result), confirmLabel, danger });
    if (!ok) return;
    const r = await api('PUT', '/api/rules', renumbered(after));
    if (!r.ok) { notify('Enregistrement impossible : ' + ((r.data && r.data.message) || 'erreur de la console') + '.', { kind: 'error' }); return; }
    state.rules = r.data.rules;
    saved = sorted(state.rules);
    order = saved.slice();
    showIssues(r.data.issues);
    draw();
    drawOrderPanel();
    refreshSummary();
    notify(done, { kind: 'success' });
    await refreshStatus();
  }

  function toggle(rule) {
    const after = saved.map((r) => (r === rule ? { ...clone(r), enabled: r.enabled === false } : r));
    const on = rule.enabled === false;
    return saveWithImpact(after, {
      title: (on ? 'Réactiver' : 'Désactiver') + ' « ' + ruleLabel(rule) + ' » ?',
      confirmLabel: on ? 'Réactiver' : 'Désactiver',
      done: '« ' + ruleLabel(rule) + ' » ' + (on ? 'réactivée' : 'désactivée') + '. Pensez à publier.',
    });
  }

  function removeRule(rule) {
    return saveWithImpact(saved.filter((r) => r !== rule), {
      title: 'Supprimer « ' + ruleLabel(rule) + ' » ?', confirmLabel: 'Supprimer', danger: true,
      done: '« ' + ruleLabel(rule) + ' » supprimée. Pensez à publier.',
    });
  }

  // « À vérifier » : seulement s'il y a un problème, au-dessus de la liste.
  function showIssues(issues) {
    const byId = new Map(saved.filter((r) => r.id).map((r) => [r.id, r]));
    const list2 = (issues || []).map((i) => ({ severity: i.severity, message: i.message, subject: i.ruleId && byId.has(i.ruleId) ? 'Affectation « ' + ruleLabel(byId.get(i.ruleId)) + ' »' : (i.ruleId ? 'Affectation ' + i.ruleId : 'Affectations') }));
    issuesBox.replaceChildren(list2.length ? h('section', { class: 'card stack rules-issues', 'aria-labelledby': 'rules-issues-title' }, h('h2', { id: 'rules-issues-title', text: 'À vérifier' }), issuesList(list2)) : '');
  }

  const initial = await api('GET', '/api/rules');
  showIssues(initial.data && initial.data.issues);
  draw();
  drawOrderPanel();
  main.replaceChildren(
    pageHeader({
      title: 'Affectations',
      description: 'Qui reçoit quelle signature, et quand.',
      actions: [orderButton, newLink],
      help: [
        'Pour chaque personne, les affectations sont lues de haut en bas : la première qui la concerne (et dont elle n\'est pas exclue par une exception) décide de sa signature. L\'ordre de la liste est donc la priorité.',
        'Une affectation désactivée, ou une campagne en dehors de sa période (dates incluses), est sautée : la signature habituelle revient toute seule.',
        'Gardez « Tout le monde » tout en bas : c\'est l\'affectation par défaut.',
        'Pour changer la priorité : « Changer l\'ordre », puis faites glisser la poignée ⠿, utilisez ↑ ↓, ou placez-vous sur la poignée et appuyez sur les flèches haut/bas. Vous voyez qui change de signature avant de valider.',
        'Rien n\'est envoyé aux postes avant la publication.',
      ],
    }),
    issuesBox,
    orderPanel,
    list,
    live);
  refreshSummary();
  if (recent) {
    const li = list.querySelector('[data-rule-id="' + CSS.escape(recent) + '"]');
    if (li) { li.scrollIntoView({ block: 'center' }); const link = li.querySelector('.btn-link'); if (link) link.focus({ preventScroll: true }); }
    history.replaceState(null, '', '#/rules');
  }
}

// =====================================================================================================================
// FORMULAIRE GUIDÉ
// =====================================================================================================================

async function renderForm(main, params) {
  let saved = sorted(state.rules);
  const today = isoToday();
  let editingId = params.get('regle') || null;
  let original = editingId ? saved.find((r) => r.id === editingId) : null;
  if (editingId && !original) {
    main.replaceChildren(h('div', { class: 'stack' }, h('h1', { text: 'Affectation introuvable' }),
      h('p', { class: 'muted', text: 'Elle a peut-être été supprimée.' }), h('a', { class: 'btn-link', href: '#/rules', text: 'Voir toutes les affectations' })));
    return;
  }
  const copyOf = !original && params.get('copie') ? saved.find((r) => r.id === params.get('copie')) : null;
  const presetTemplate = params.get('modele');
  let others = saved.filter((r) => r !== original);
  const defaultPosition = () => {
    for (let i = others.length - 1; i >= 0; i--) if (others[i].target.kind === 'All' && others[i].enabled !== false) return i;
    return others.length;
  };
  let draft = original ? clone(original)
    : copyOf ? { ...clone(copyOf), id: '', name: ruleLabel(copyOf) + ' (copie)' }
      : {
        id: '', name: '', priority: 0, enabled: true, target: { kind: 'Group', value: null }, exclusions: [], action: 'ApplyTemplate',
        templateId: presetTemplate && state.templates.some((t) => t.id === presetTemplate) ? presetTemplate : null, lock: 'Enforced', validFrom: null, validUntil: null,
      };
  let position = original ? saved.indexOf(original) : copyOf ? Math.min(saved.indexOf(copyOf) + 1, others.length) : defaultPosition();
  let nameTouched = Boolean(original || copyOf);
  let periodMode = Boolean(draft.validFrom || draft.validUntil);
  let snapshot = '';
  const takeSnapshot = () => JSON.stringify({ draft, position, periodMode });
  snapshot = takeSnapshot();
  const dirty = () => takeSnapshot() !== snapshot;
  const fullList = () => [...others.slice(0, position), draft, ...others.slice(position)];

  // ---------- éléments ----------
  const errorBox = h('div', { class: 'error-box', role: 'alert', id: 'rule-form-error', hidden: true, tabindex: '-1' });
  const sentenceBox = h('div', { id: 'rule-sentence' });
  const problemsBox = h('div', { id: 'rule-problems' });
  const coverageBox = h('div', { id: 'rule-coverage', 'aria-live': 'polite' });
  const changesBox = h('div', { id: 'rule-changes' });
  const timelineBox = h('div', { id: 'rule-timeline' });
  const saveButton = h('button', { type: 'button', class: 'primary', id: 'rule-save', text: original ? 'Enregistrer les modifications' : 'Enregistrer l\'affectation' });
  const fieldErrors = {};
  const fieldError = (key) => (fieldErrors[key] = h('p', { class: 'field-error', id: 'err-' + key, role: 'alert', hidden: true }));

  // ---------- étape 1 : signature ----------
  const sigFilter = state.templates.length > 8 ? h('input', { type: 'search', placeholder: 'Rechercher une signature…', 'aria-label': 'Rechercher une signature', class: 'sig-filter' }) : null;
  const sigList = h('div', { class: 'choice-grid', role: 'radiogroup', 'aria-labelledby': 'step-sig-title', id: 'sig-choices' });
  function drawSignatures() {
    const f = sigFilter ? fold(sigFilter.value) : '';
    // hint : infobulle (la carte reste sur une ligne).
    const choice = (value, label, hint, checked) => {
      const input = h('input', { type: 'radio', name: 'rule-signature', value, checked, id: 'sig-' + value.replace(/[^a-z0-9-]/gi, '_') });
      input.addEventListener('change', () => {
        if (value === 'none') { draft.action = 'NoSignature'; draft.templateId = null; } else { draft.action = 'ApplyTemplate'; draft.templateId = value.slice(2); }
        changed();
      });
      return h('label', { class: 'choice' + (checked ? ' checked' : '') + (value === 'none' ? ' choice-none' : ''), for: input.id, title: hint || undefined }, input, h('span', { class: 'choice-text' }, h('strong', { text: label })));
    };
    const templates = [...state.templates].sort((a, b) => a.name.localeCompare(b.name, 'fr')).filter((t) => !f || fold(t.name).includes(f));
    sigList.replaceChildren(
      ...templates.map((t) => choice('t:' + t.id, t.name, null, draft.action !== 'NoSignature' && draft.templateId === t.id)),
      choice('none', 'Aucune signature', 'Pour les comptes techniques, les adresses d\'envoi automatique…', draft.action === 'NoSignature'));
  }
  if (sigFilter) sigFilter.addEventListener('input', drawSignatures);

  const templateLink = h('p', { class: 'small-text', id: 'template-link' });
  const drawTemplateLink = () => templateLink.replaceChildren(draft.action !== 'NoSignature' && draft.templateId
    ? contextLink({ href: '#/templates/' + encodeURIComponent(draft.templateId), text: 'Voir ou modifier le modèle « ' + templateName(draft.templateId) + ' »' }) : '');

  // ---------- étape 2 : population ----------
  const targetKinds = h('div', { class: 'segmented', role: 'radiogroup', 'aria-labelledby': 'step-who-title' });
  const targetBox = h('div', { class: 'stack', id: 'target-box' });
  function drawTargetKinds() {
    targetKinds.replaceChildren(...[['All', 'Tout le monde'], ['Group', 'Un groupe'], ['User', 'Une personne ou une adresse']].map(([kind, label]) => {
      const input = h('input', { type: 'radio', name: 'rule-target-kind', value: kind, id: 'target-' + kind, checked: draft.target.kind === kind });
      input.addEventListener('change', () => { draft.target = { kind, value: null }; drawTarget(); changed(); });
      return h('label', { class: 'segment', for: input.id }, input, h('span', { text: label }));
    }));
  }
  function drawTarget() {
    const t = draft.target;
    targetBox.hidden = t.kind === 'All'; // « Tout le monde » : le nombre de personnes est dans la vérification
    if (t.kind === 'All') { targetBox.replaceChildren(); return; }
    if (t.value) {
      let label; let hint;
      if (t.kind === 'Group') {
        const n = (groupCounts().find(([g]) => g === t.value) || [null, 0])[1];
        const off = state.directory.filter((x) => x.enabled === false && (x.groups || []).includes(t.value)).length;
        label = 'Groupe ' + t.value;
        hint = plural(n, 'personne active', 'personnes actives') + (off ? ', ' + plural(off, 'désactivée', 'désactivées') : '');
      }
      else { const p = personByKey(t.value); label = p ? personName(p) : t.value; hint = p ? p.email : 'adresse hors annuaire'; }
      targetBox.replaceChildren(h('div', { class: 'selected-chip', id: 'target-selected' },
        h('span', {}, h('strong', { text: label }), h('span', { class: 'muted small-text', text: ' · ' + hint })),
        h('button', { type: 'button', class: 'small', text: 'Changer', 'aria-label': 'Changer : ' + label, onclick: () => { draft.target.value = null; drawTarget(); changed(); const i = targetBox.querySelector('input'); if (i) i.focus(); } })), fieldError('target'));
      return;
    }
    const pick = t.kind === 'Group'
      ? picker({ id: 'target-search', label: 'Groupe', hideLabel: true, placeholder: 'Rechercher un groupe (ex. Conservatoire)…', search: searchGroups, onPick: (item) => { draft.target.value = item.value; drawTarget(); changed(); focusAfterPick(); } })
      : picker({
        id: 'target-search', label: 'Personne ou adresse', hideLabel: true, placeholder: 'Nom ou adresse e-mail (même hors annuaire)…', search: searchPeople,
        freeText: (q) => (looksLikeAddress(q) ? { value: q.toLowerCase(), label: 'Utiliser l\'adresse « ' + q + ' »', hint: 'adresse saisie', kind: 'User' } : null),
        onPick: (item) => { draft.target.value = item.value; drawTarget(); changed(); focusAfterPick(); },
      });
    targetBox.replaceChildren(pick, fieldError('target'));
  }
  const focusAfterPick = () => { const b = targetBox.querySelector('#target-selected button'); if (b) b.focus(); };

  // ---------- étape 3 : période ----------
  const periodKinds = h('div', { class: 'segmented', role: 'radiogroup', 'aria-labelledby': 'step-when-title' });
  const periodBox = h('div', { class: 'stack', id: 'period-box' });
  const fromInput = h('input', { type: 'date', id: 'rule-from', value: draft.validFrom || '' });
  const untilInput = h('input', { type: 'date', id: 'rule-until', value: draft.validUntil || '' });
  fromInput.addEventListener('change', () => { draft.validFrom = fromInput.value || null; changed(); });
  untilInput.addEventListener('change', () => { draft.validUntil = untilInput.value || null; changed(); });
  const checkDates = h('button', { type: 'button', id: 'check-dates', text: 'Vérifier 3 dates', title: 'Qui reçoit quoi la veille du début, le premier jour et le lendemain de la fin', onclick: () => runTimeline() });
  function drawPeriodKinds() {
    periodKinds.replaceChildren(...[['always', 'Tout le temps'], ['period', 'Pendant une période']].map(([kind, label]) => {
      const input = h('input', { type: 'radio', name: 'rule-period-kind', value: kind, id: 'period-' + kind, checked: (kind === 'period') === periodMode });
      input.addEventListener('change', () => {
        periodMode = kind === 'period';
        if (!periodMode) { draft.validFrom = null; draft.validUntil = null; fromInput.value = ''; untilInput.value = ''; timelineBox.replaceChildren(); }
        drawPeriod(); changed();
        if (periodMode) fromInput.focus();
      });
      return h('label', { class: 'segment', for: input.id }, input, h('span', { text: label }));
    }));
  }
  function drawPeriod() {
    periodBox.hidden = !periodMode;
    if (!periodMode) { periodBox.replaceChildren(); return; }
    periodBox.replaceChildren(
      h('div', { class: 'row period-fields' },
        h('div', { class: 'field' }, h('label', { for: 'rule-from', text: 'Premier jour (inclus)' }), fromInput),
        h('div', { class: 'field' }, h('label', { for: 'rule-until', text: 'Dernier jour (inclus)' }), untilInput),
        h('div', { class: 'field period-check' }, checkDates)),
      fieldError('period'),
      timelineBox);
  }

  async function runTimeline() {
    const problems = validate().filter((p) => p.key !== 'name');
    if (problems.length) { showProblems(problems, true); return; }
    const from = draft.validFrom; const until = draft.validUntil;
    const dates = [];
    if (from) dates.push({ date: addDays(from, -1), label: 'Veille du début', kind: 'before' }, { date: from, label: 'Premier jour', kind: 'first' });
    else dates.push({ date: today, label: 'Aujourd\'hui', kind: 'first' });
    if (until) dates.push({ date: addDays(until, 1), label: 'Lendemain de la fin', kind: 'after' });
    timelineBox.replaceChildren(h('p', { class: 'muted', text: 'Vérification en cours…' }));
    const t = await timelineFor(fullList(), position, dates.map((d) => d.date));
    timelineBox.replaceChildren(h('h3', { class: 'small-title', tabindex: '-1', id: 'timeline-title', text: 'Qui reçoit quoi à ces dates' }), timelineView(t, dates));
    const title = timelineBox.querySelector('#timeline-title');
    if (title) title.focus();
  }

  // ---------- étape 4 : exceptions ----------
  const exceptionsBox = h('div', { class: 'stack', id: 'exceptions-box' });
  function drawExceptions() {
    const chips = draft.exclusions.length
      ? h('ul', { class: 'chips exclusion-list', id: 'exclusion-list' }, draft.exclusions.map((e, i) => {
        const p = e.kind === 'User' ? personByKey(e.value) : null;
        const text = e.kind === 'Group' ? 'Groupe ' + e.value : (p ? personName(p) + ' (' + p.email + ')' : e.value);
        return h('li', { class: 'chip-static' }, h('span', { text }),
          h('button', { type: 'button', class: 'chip-remove', 'aria-label': 'Retirer l\'exception ' + text, text: '✕', onclick: () => { draft.exclusions.splice(i, 1); drawExceptions(); changed(); const inp = exceptionsBox.querySelector('input'); if (inp) inp.focus(); } }));
      }))
      : null;
    const pick = picker({
      id: 'exclusion-search', label: 'Exclure une personne, une adresse ou un groupe', hideLabel: true, placeholder: 'Exclure une personne, une adresse ou un groupe…',
      search: (q) => [...searchGroups(q).map((g) => ({ ...g, label: 'Groupe ' + g.label })), ...searchPeople(q)],
      freeText: (q) => (looksLikeAddress(q) ? { value: q.toLowerCase(), label: 'Exclure l\'adresse « ' + q + ' »', hint: 'adresse saisie', kind: 'User' } : null),
      onPick: (item) => {
        if (draft.exclusions.some((e) => e.kind === item.kind && fold(e.value) === fold(item.value))) { notify('Cette exception existe déjà.', { kind: 'warning' }); return; }
        draft.exclusions.push({ kind: item.kind, value: item.value });
        drawExceptions();
        changed();
        const inp = exceptionsBox.querySelector('input'); if (inp) inp.focus();
      },
    });
    exceptionsBox.replaceChildren(...[chips, pick].filter(Boolean));
  }

  // ---------- étape 5 : nom ; réglages avancés (priorité, verrouillage, active) ----------
  const nameInput = h('input', { type: 'text', id: 'rule-name', maxlength: '200', value: draft.name || '' });
  nameInput.addEventListener('input', () => { nameTouched = true; draft.name = nameInput.value; changed(); });
  const positionSelect = h('select', { id: 'rule-position' });
  function drawPositions() {
    positionSelect.replaceChildren(...Array.from({ length: others.length + 1 }, (_, i) => h('option', {
      value: String(i), text: i === 0 ? 'Priorité 1 — en premier' : 'Priorité ' + (i + 1) + ' — après « ' + ruleLabel(others[i - 1]) + ' »',
    })));
    positionSelect.value = String(position);
  }
  positionSelect.addEventListener('change', () => { position = Number(positionSelect.value); changed(); });
  const lockBox = h('div', { class: 'stack', role: 'radiogroup', 'aria-label': 'Verrouillage' });
  function drawLock() {
    lockBox.replaceChildren(...[['Enforced', 'Imposée (recommandé)', 'La personne ne peut pas la modifier ni en choisir une autre.'], ['FillOnly', 'Modifiable par la personne', 'La signature est proposée dans Outlook ; la personne peut la changer.']].map(([value, label, hint]) => {
      const input = h('input', { type: 'radio', name: 'rule-lock', value, id: 'lock-' + value, checked: (draft.lock || 'Enforced') === value });
      input.addEventListener('change', () => { draft.lock = value; changed(); });
      return h('label', { class: 'choice', for: input.id }, input, h('span', { class: 'choice-text' }, h('strong', { text: label }), h('span', { class: 'muted small-text', text: hint })));
    }));
  }
  const enabledInput = h('input', { type: 'checkbox', id: 'rule-enabled', checked: draft.enabled !== false });
  enabledInput.addEventListener('change', () => { draft.enabled = enabledInput.checked; changed(); });
  // Résumé des réglages avancés, lisible sans les déplier : « priorité 2, imposée ».
  const advancedSummary = h('span', { class: 'advanced-values' });
  const drawAdvancedSummary = () => {
    advancedSummary.textContent = ' : priorité ' + (position + 1) + ', ' + ((draft.lock || 'Enforced') === 'Enforced' ? 'imposée' : 'modifiable par la personne') + (draft.enabled === false ? ', désactivée' : '');
  };

  // ---------- validation ----------
  function validate() {
    const problems = [];
    if (draft.action !== 'NoSignature' && !draft.templateId) problems.push({ key: 'signature', step: 'step-sig', message: 'Choisissez la signature (étape 1).' });
    if (draft.target.kind !== 'All' && !draft.target.value) problems.push({ key: 'target', step: 'step-who', message: draft.target.kind === 'Group' ? 'Choisissez le groupe (étape 2).' : 'Choisissez la personne ou l\'adresse (étape 2).' });
    if (periodMode && !draft.validFrom && !draft.validUntil) problems.push({ key: 'period', step: 'step-when', message: 'Indiquez au moins le premier ou le dernier jour de la période (étape 3).' });
    if (draft.validFrom && draft.validUntil && draft.validFrom > draft.validUntil) problems.push({ key: 'period', step: 'step-when', message: 'Le premier jour doit être avant le dernier jour (étape 3).' });
    if (!String(draft.name || '').trim()) problems.push({ key: 'name', step: 'step-name', message: 'Donnez un nom à l\'affectation (étape 5).' });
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

  // ---------- vérification (calculée sur le brouillon) ----------
  function referenceDate() {
    if (periodMode && draft.validFrom && draft.validFrom > today) return { date: draft.validFrom, label: 'le ' + dayTextAuto(draft.validFrom) + ' (premier jour)' };
    if (periodMode && draft.validUntil && draft.validUntil < today) return { date: draft.validUntil, label: 'le ' + dayTextAuto(draft.validUntil) + ' (dernier jour, période terminée)' };
    return { date: today, label: 'aujourd\'hui' };
  }

  let verifyToken = 0;
  const verify = debounce(async () => {
    const token = ++verifyToken;
    const problems = validate();
    const blocking = problems.filter((p) => p.key !== 'name');
    if (blocking.length) {
      coverageBox.replaceChildren(h('p', { class: 'muted', text: 'Complétez les étapes pour voir qui recevra cette signature.' }));
      changesBox.replaceChildren();
      return;
    }
    coverageBox.replaceChildren(h('p', { class: 'muted', text: 'Calcul en cours…' }));
    const ref = referenceDate();
    const list = fullList();
    // « Ce qui change » : seulement pour une nouvelle affectation ou une saisie modifiée (sinon rien ne change).
    const showChanges = !original || dirty();
    const [c, diff] = await Promise.all([coverageFor(list, position, ref.date), showChanges ? compareRules(saved, list) : null]);
    if (token !== verifyToken) return;
    coverageBox.replaceChildren(gapView(c, draft, { dateLabel: ref.label, signature: templateName(draft.templateId), savedId: original && !dirty() ? original.id : null, date: ref.date }));
    changesBox.replaceChildren(showChanges ? changesView(diff, {
      fold: true,
      lead: original ? 'Avec ces modifications : ' : 'Avec cette affectation : ',
      empty: original ? 'Avec ces modifications, personne ne change de signature.' : 'Personne ne change de signature (une affectation plus prioritaire les concerne déjà toutes ?).',
    }) : '');
  }, 350);

  function changed() {
    if (!nameTouched) { draft.name = autoName(draft); nameInput.value = draft.name; }
    sentenceBox.replaceChildren(sentence(draft, { className: 'assign-sentence big' }));
    drawTemplateLink();
    drawAdvancedSummary();
    sigList.querySelectorAll('.choice').forEach((label) => label.classList.toggle('checked', label.querySelector('input').checked));
    const problems = validate();
    if (problemsBox.childElementCount) showProblems(problems, false);
    if (dirty()) document.body.dataset.unsaved = '1'; else delete document.body.dataset.unsaved;
    timelineBox.replaceChildren();
    verify();
  }

  // ---------- enregistrement ----------
  async function save() {
    errorBox.hidden = true;
    const problems = validate();
    if (problems.length) {
      showProblems(problems, true);
      return { ok: false, message: 'Affectation incomplète : ' + problems.map((p) => p.message).join(' ') };
    }
    if (!periodMode) { draft.validFrom = null; draft.validUntil = null; }
    draft.name = String(draft.name).trim();
    saveButton.disabled = true;
    const list = renumbered(fullList());
    const r = await api('PUT', '/api/rules', list);
    saveButton.disabled = false;
    if (!r.ok) {
      const message = (r.data && r.data.message) || 'la console n\'a pas pu enregistrer (erreur ' + r.status + ')';
      errorBox.replaceChildren(h('p', {}, h('strong', { text: 'Affectation non enregistrée : ' }), message + '. Votre saisie est conservée : corrigez-la puis enregistrez de nouveau.'));
      errorBox.hidden = false;
      errorBox.focus();
      return { ok: false, message: 'Affectation non enregistrée : ' + message + '.' };
    }
    state.rules = r.data.rules;
    const savedList = sorted(state.rules);
    const id = (savedList[position] || {}).id;
    saved = savedList;
    original = saved.find((x) => x.id === id) || null;
    editingId = id;
    others = saved.filter((x) => x !== original);
    draft = original ? clone(original) : draft;
    position = original ? saved.indexOf(original) : position;
    nameTouched = true;
    drawPositions();
    snapshot = takeSnapshot();
    delete document.body.dataset.unsaved;
    history.replaceState(null, '', '#/rules?regle=' + encodeURIComponent(id));
    saveButton.textContent = 'Enregistrer les modifications';
    const errors = (r.data.issues || []).filter((i) => String(i.severity) === 'Error');
    notify(errors.length ? 'Affectation enregistrée, mais ' + plural(errors.length, 'erreur empêchera', 'erreurs empêcheront') + ' la publication : voir « À vérifier » dans la liste.' : 'Affectation enregistrée. Elle sera appliquée aux postes à la prochaine publication.', { kind: errors.length ? 'warning' : 'success' });
    await refreshStatus();
    return { ok: true, id };
  }

  setLeaveGuard(() => (dirty() ? 'L\'affectation « ' + (String(draft.name || '').trim() || 'sans nom') + ' » n\'est pas enregistrée.' : null), { save });

  saveButton.addEventListener('click', async () => {
    const r = await save();
    if (r.ok) location.hash = '#/rules?enregistree=' + encodeURIComponent(r.id);
  });

  async function removeFromForm() {
    const after = saved.filter((r) => r !== original);
    const diff = await compareRules(saved, after);
    const ok = await confirmDialog({ title: 'Supprimer « ' + ruleLabel(original) + ' » ?', message: 'Voici qui change de signature (rien n\'est envoyé aux postes avant la publication) :', details: changesView(diff), confirmLabel: 'Supprimer', danger: true });
    if (!ok) return;
    const r = await api('PUT', '/api/rules', renumbered(after));
    if (!r.ok) { notify('Suppression impossible : ' + ((r.data && r.data.message) || 'erreur de la console') + '.', { kind: 'error' }); return; }
    state.rules = r.data.rules;
    snapshot = takeSnapshot();
    delete document.body.dataset.unsaved;
    notify('Affectation supprimée. Pensez à publier.', { kind: 'success' });
    await refreshStatus();
    location.hash = '#/rules';
  }

  // ---------- mise en page : une seule carte, cinq étapes compactes ----------
  const step = (id, number, title, ...content) => h('section', { class: 'stack form-step', id, 'aria-labelledby': id + '-title', tabindex: '-1' },
    h('h2', { id: id + '-title' }, h('span', { class: 'step-number', 'aria-hidden': 'true', text: String(number) }), h('span', { text: title })),
    ...content);

  drawSignatures();
  drawTargetKinds();
  drawTarget();
  drawPeriodKinds();
  drawPeriod();
  drawExceptions();
  drawPositions();
  drawLock();

  const title = original ? 'Modifier « ' + ruleLabel(original) + ' »' : 'Nouvelle affectation';
  main.replaceChildren(
    h('div', { class: 'page-head' },
      h('div', { class: 'page-head-text' }, h('a', { href: '#/rules', class: 'back-link-inline', text: '← Toutes les affectations' }), h('h1', { text: title }),
        helpTip([
          'La vérification (à droite, ou sous le formulaire sur tablette) est calculée sur votre saisie : rien n\'est enregistré avant « Enregistrer », rien n\'est envoyé aux postes avant la publication.',
          'Période : le premier et le dernier jour sont inclus. La signature habituelle revient toute seule le lendemain du dernier jour, sans republier. Laissez un jour vide pour « à partir du » ou « jusqu\'au ». « Vérifier 3 dates » montre qui reçoit quoi la veille du début, le premier jour et le lendemain de la fin.',
          'Exceptions : une personne exclue n\'est pas concernée par cette affectation ; c\'est l\'affectation suivante de la liste qui décide pour elle.',
          'Priorité (dans « Réglages avancés ») : si une personne est concernée par plusieurs affectations, c\'est la plus haute dans la liste qui décide.',
        ]))),
    errorBox,
    h('div', { class: 'rule-form-layout' },
      h('div', { class: 'stack rule-form-main' },
        h('div', { class: 'card rule-form-steps' },
          step('step-sig', 1, 'Quelle signature ?', sigFilter, sigList, fieldError('signature'), templateLink),
          step('step-who', 2, 'Pour qui ?', targetKinds, targetBox),
          step('step-when', 3, 'Quand ?', periodKinds, periodBox),
          step('step-except', 4, 'Exceptions (facultatif)', exceptionsBox),
          step('step-name', 5, 'Nom',
            h('div', { class: 'field' }, h('label', { for: 'rule-name', class: 'sr-only', text: 'Nom de l\'affectation' }), nameInput, fieldError('name')),
            h('details', { class: 'advanced' }, h('summary', {}, h('span', { text: 'Réglages avancés' }), advancedSummary),
              h('div', { class: 'stack advanced-body' },
                h('div', { class: 'field' }, h('label', { for: 'rule-position', text: 'Priorité (place dans la liste)' }), positionSelect),
                h('h3', { class: 'small-title', text: 'Verrouillage' }), lockBox,
                h('label', { class: 'checkbox-row', for: 'rule-enabled' }, enabledInput, h('span', { text: 'Affectation active (décochez pour la mettre de côté sans la supprimer)' })))))),
        h('div', { class: 'row form-actions' },
          original ? h('button', { type: 'button', class: 'ghost form-delete', id: 'rule-delete', text: 'Supprimer cette affectation', onclick: removeFromForm }) : null,
          h('a', { class: 'btn-link', href: '#/rules', text: 'Annuler' }),
          saveButton)),
      h('aside', { class: 'card stack rule-check', 'aria-labelledby': 'check-title' },
        h('h2', { id: 'check-title', text: 'Vérification' }),
        sentenceBox, problemsBox, coverageBox, changesBox)));
  changed();
  snapshot = takeSnapshot(); // le nom proposé automatiquement ne compte pas comme une modification
  delete document.body.dataset.unsaved;
  const focusTarget = presetTemplate && !original ? document.getElementById('target-Group') : main.querySelector('h1');
  if (focusTarget) focusTarget.focus({ preventScroll: true });
}

