// ---------- vue : affectations (qui reçoit quelle signature, et quand) ----------
// Au repos : une liste lisible, une ligne = une phrase. L'ordre de la liste EST la priorité (la première affectation qui
// concerne une personne décide) : changer l'ordre montre d'abord qui change de signature, puis se valide explicitement.
// Créer / modifier : formulaire guidé (signature, population, période, exceptions, nom et priorité) avec vérification
// calculée par la console sur le brouillon (écart population / bénéficiaires, campagne à trois dates, qui change).
// Les règles métier ne changent pas : ordre d'évaluation, dates incluses, exceptions, verrouillage (voir docs/chantiers/ux-affectations.md).
import {
  state, h, api, icon, notify, issuesList, personName, refreshStatus, debounce, isoToday,
  setLeaveGuard, contextLink, goWithReturn, confirmDialog, badge, emptyState,
} from './core.js';
import {
  sentence, stateOf, STATE_LABELS, plural, ruleLabel, templateName, autoName, personByKey, addDays, dayTextAuto, subjectText,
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
  const today = isoToday();
  const recent = params.get('enregistree');
  const live = h('div', { class: 'sr-only', 'aria-live': 'polite', id: 'rules-live' });
  const list = h('ol', { class: 'assign-list', id: 'assign-list', 'aria-label': 'Affectations, de la plus prioritaire à la moins prioritaire' });
  const orderPanel = h('section', { class: 'card stack order-panel', id: 'order-panel', hidden: true, 'aria-labelledby': 'order-title', tabindex: '-1' });
  const issuesBox = h('div', { id: 'rules-issues' });
  let dragged = null;

  const pendingOrder = () => order.length !== saved.length || order.some((r, i) => r !== saved[i]);

  setLeaveGuard(() => (pendingOrder() ? 'Le nouvel ordre des affectations n\'est pas enregistré.' : null), { save: () => validateOrder() });

  // ---------- ordre (priorité) ----------

  function move(from, to, focus) {
    if (to < 0 || to >= order.length || from === to) return;
    const [rule] = order.splice(from, 1);
    order.splice(to, 0, rule);
    draw();
    live.textContent = '« ' + ruleLabel(rule) + ' » : priorité ' + (to + 1) + ' sur ' + order.length + '. Nouvel ordre non enregistré.';
    if (focus) { const handle = list.querySelectorAll('.drag-handle')[to]; if (handle) handle.focus(); }
    orderChanged();
  }

  const orderChanged = debounce(async () => {
    refreshSummary();
    if (!pendingOrder()) { impact = null; drawOrderPanel(); return; }
    impact = null;
    drawOrderPanel();
    const snapshot = order.slice();
    const result = await compareRules(saved, order);
    if (snapshot.some((r, i) => r !== order[i])) return; // l'ordre a encore changé
    impact = result;
    drawOrderPanel();
  }, 350);

  function drawOrderPanel() {
    const pending = pendingOrder();
    orderPanel.hidden = !pending;
    if (!pending) { orderPanel.replaceChildren(); document.body.dataset.unsaved && delete document.body.dataset.unsaved; return; }
    document.body.dataset.unsaved = '1';
    const validate = h('button', { type: 'button', class: 'primary', id: 'order-validate', text: 'Valider le nouvel ordre', disabled: !impact || Boolean(impact.error) || undefined, onclick: () => validateOrder() });
    orderPanel.replaceChildren(
      h('h2', { id: 'order-title', text: 'Nouvel ordre de priorité, pas encore enregistré' }),
      h('p', { class: 'small-text', text: 'Vérifiez qui change de signature avec ce nouvel ordre (aujourd\'hui et pendant les campagnes programmées), puis validez. Rien n\'est envoyé aux postes avant la publication.' }),
      changesView(impact, { empty: 'Personne ne change de signature avec ce nouvel ordre.', title: (n) => plural(n, 'personne changera de signature', 'personnes changeront de signature') }),
      h('div', { class: 'row' }, h('button', { type: 'button', text: 'Annuler', id: 'order-cancel', onclick: () => { order = saved.slice(); impact = null; draw(); drawOrderPanel(); refreshSummary(); live.textContent = 'Ordre d\'origine rétabli.'; } }), validate));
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
    delete document.body.dataset.unsaved;
    showIssues(r.data.issues);
    draw();
    drawOrderPanel();
    refreshSummary();
    notify('Nouvel ordre enregistré. Il sera appliqué aux postes à la prochaine publication.', { kind: 'success' });
    await refreshStatus();
    return { ok: true };
  }

  // ---------- bilan par affectation ----------

  const refreshSummary = debounce(async () => {
    const snapshot = order.slice();
    const r = await api('POST', '/api/rules/summary', { rules: renumbered(order), date: today });
    if (!r.ok || !Array.isArray(r.data) || snapshot.some((x, i) => x !== order[i])) return;
    summary = new Map(r.data.map((s) => [snapshot[s.index], s]));
    list.querySelectorAll('.assign-row').forEach((li, i) => {
      const old = li.querySelector('.assign-meta');
      if (old && order[i]) old.replaceWith(meta(order[i], i));
    });
  }, 150);

  function meta(rule, index) {
    const s = summary.get(rule);
    const items = [];
    if (s) {
      const ref = s.referenceDate;
      const href = '#/result/rule:' + encodeURIComponent(rule.id) + (ref !== today ? '?date=' + ref : '');
      let text;
      if (rule.enabled === false) text = 'désactivée : concernerait ' + plural(s.population, 'personne', 'personnes');
      else if (rule.action === 'NoSignature') text = plural(s.applied, 'personne sans signature', 'personnes sans signature');
      else text = plural(s.applied, 'bénéficiaire', 'bénéficiaires');
      if (rule.enabled !== false && s.state === 'upcoming') text += ' pendant la campagne';
      if (rule.enabled !== false && s.state === 'ended') text += ' (dernier jour)';
      items.push(rule.enabled === false ? h('span', { text }) : contextLink({ href, text, className: 'assign-who', attrs: { 'data-count': String(s.applied) } }));
    } else {
      items.push(h('span', { class: 'muted', text: 'calcul…' }));
    }
    const exceptions = (rule.exclusions || []).length;
    if (exceptions) items.push(h('span', { text: plural(exceptions, 'exception', 'exceptions') }));
    items.push(h('span', { text: 'Priorité ' + (index + 1) }));
    if (rule.lock === 'FillOnly') items.push(h('span', { text: 'modifiable par la personne' }));
    return h('p', { class: 'assign-meta' }, items.map((item, i) => [i ? h('span', { class: 'sep', 'aria-hidden': 'true', text: ' · ' }) : null, item]).flat());
  }

  // ---------- lignes ----------

  function orderControls(rule, index) {
    const handle = h('button', {
      type: 'button', class: 'drag-handle', 'aria-label': 'Changer la priorité de « ' + ruleLabel(rule) + ' » (priorité ' + (index + 1) + ') : flèches haut et bas',
      title: 'Glisser pour changer la priorité, ou flèches haut/bas au clavier', text: '⠿',
    });
    handle.addEventListener('keydown', (e) => {
      if (e.key === 'ArrowUp') { e.preventDefault(); move(index, index - 1, true); }
      if (e.key === 'ArrowDown') { e.preventDefault(); move(index, index + 1, true); }
    });
    handle.addEventListener('pointerdown', () => { handle.closest('li').draggable = true; });
    return h('div', { class: 'assign-order' },
      handle,
      h('span', { class: 'assign-priority', 'aria-hidden': 'true', text: String(index + 1) }),
      h('span', { class: 'move-buttons' },
        h('button', { type: 'button', class: 'small move', text: '↑', 'aria-label': 'Monter « ' + ruleLabel(rule) + ' »', disabled: index === 0 || undefined, onclick: () => move(index, index - 1) }),
        h('button', { type: 'button', class: 'small move', text: '↓', 'aria-label': 'Descendre « ' + ruleLabel(rule) + ' »', disabled: index === order.length - 1 || undefined, onclick: () => move(index, index + 1) })));
  }

  function attachDrag(li, index) {
    li.addEventListener('dragstart', (e) => { dragged = index; li.classList.add('dragging'); e.dataTransfer.effectAllowed = 'move'; e.dataTransfer.setData('text/plain', String(index)); });
    li.addEventListener('dragend', () => { li.draggable = false; li.classList.remove('dragging'); dragged = null; list.querySelectorAll('.drop-target').forEach((x) => x.classList.remove('drop-target')); });
    li.addEventListener('dragover', (e) => { if (dragged === null) return; e.preventDefault(); li.classList.add('drop-target'); });
    li.addEventListener('dragleave', () => li.classList.remove('drop-target'));
    li.addEventListener('drop', (e) => { e.preventDefault(); const from = dragged; dragged = null; if (from !== null) move(from, index); });
  }

  function moreMenu(rule) {
    const blocked = pendingOrder();
    const item = (label, onclick, danger) => h('button', {
      type: 'button', role: 'menuitem', class: 'menu-item' + (danger ? ' danger' : ''), text: label, disabled: blocked || undefined,
      title: blocked ? 'Validez ou annulez d\'abord le nouvel ordre.' : undefined,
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
    const label = STATE_LABELS[st];
    const isDefault = rule.target.kind === 'All' && index === order.length - 1;
    const li = h('li', { class: 'assign-row state-' + st + (rule.id && rule.id === recent ? ' recent' : ''), 'data-rule-id': rule.id || '' },
      orderControls(rule, index),
      h('div', { class: 'assign-main' },
        h('div', { class: 'assign-title' },
          h('span', { class: 'assign-name', text: ruleLabel(rule) }),
          label ? badge(label.text, label.kind) : null,
          isDefault ? badge('Par défaut', 'neutral') : null),
        sentence(rule),
        isDefault ? h('p', { class: 'muted small-text', text: 'Pour toutes les personnes qu\'aucune affectation plus prioritaire ne concerne.' }) : null,
        meta(rule, index)),
      h('div', { class: 'assign-actions' },
        h('a', { class: 'btn-link', href: '#/rules?regle=' + encodeURIComponent(rule.id), 'aria-label': 'Modifier « ' + ruleLabel(rule) + ' »' }, h('span', { text: 'Modifier' })),
        moreMenu(rule)));
    attachDrag(li, index);
    return li;
  }

  function draw() {
    list.replaceChildren(...order.map(row));
    if (!order.length) list.replaceChildren(h('li', {}, emptyState({ icon: 'rules', title: 'Aucune affectation', text: 'Créez une affectation pour dire qui reçoit quelle signature.' })));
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

  function showIssues(issues) {
    const byId = new Map(saved.filter((r) => r.id).map((r) => [r.id, r]));
    const list2 = (issues || []).map((i) => ({ severity: i.severity, message: i.message, subject: i.ruleId && byId.has(i.ruleId) ? 'Affectation « ' + ruleLabel(byId.get(i.ruleId)) + ' »' : (i.ruleId ? 'Affectation ' + i.ruleId : 'Affectations') }));
    issuesBox.replaceChildren(list2.length ? h('section', { class: 'card stack', 'aria-labelledby': 'rules-issues-title' }, h('h2', { id: 'rules-issues-title', text: 'À vérifier' }), issuesList(list2)) : '');
  }

  const initial = await api('GET', '/api/rules');
  showIssues(initial.data && initial.data.issues);
  draw();
  main.replaceChildren(
    h('div', { class: 'page-head' },
      h('div', { class: 'page-head-text' }, h('h1', { text: 'Affectations' }),
        h('p', { class: 'muted', text: 'Qui reçoit quelle signature, et quand. Pour chaque personne, la première affectation de la liste qui la concerne décide : l\'ordre de la liste est la priorité.' })),
      h('div', { class: 'row page-actions' }, h('a', { class: 'btn-link primary', id: 'rule-new', href: '#/rules?nouvelle=1' }, icon('plus'), h('span', { text: 'Nouvelle affectation' })))),
    h('details', { class: 'card order-help' },
      h('summary', { text: 'Comment la priorité fonctionne' }),
      h('ol', { class: 'steps' },
        h('li', { text: 'Pour chaque personne, les affectations sont lues de haut en bas.' }),
        h('li', { text: 'La première qui la concerne (et dont elle n\'est pas exclue par une exception) décide de sa signature ; les suivantes sont ignorées pour elle.' }),
        h('li', { text: 'Une affectation désactivée, ou une campagne en dehors de sa période (dates incluses), est sautée : la signature habituelle revient toute seule.' }),
        h('li', { text: 'Gardez « Tout le monde » tout en bas : c\'est l\'affectation par défaut.' })),
      h('p', { class: 'muted small-text', text: 'Pour changer la priorité : faites glisser la poignée ⠿, utilisez ↑ ↓, ou placez-vous sur la poignée et appuyez sur les flèches haut/bas. Le nouvel ordre se valide après avoir vu qui change de signature.' })),
    orderPanel,
    list,
    live,
    issuesBox);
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
    const choice = (value, label, hint, checked) => {
      const input = h('input', { type: 'radio', name: 'rule-signature', value, checked, id: 'sig-' + value.replace(/[^a-z0-9-]/gi, '_') });
      input.addEventListener('change', () => {
        if (value === 'none') { draft.action = 'NoSignature'; draft.templateId = null; } else { draft.action = 'ApplyTemplate'; draft.templateId = value.slice(2); }
        changed();
      });
      return h('label', { class: 'choice' + (checked ? ' checked' : ''), for: input.id }, input, h('span', { class: 'choice-text' }, h('strong', { text: label }), hint ? h('span', { class: 'muted small-text', text: hint }) : null));
    };
    const templates = [...state.templates].sort((a, b) => a.name.localeCompare(b.name, 'fr')).filter((t) => !f || fold(t.name).includes(f));
    sigList.replaceChildren(
      ...templates.map((t) => choice('t:' + t.id, t.name, null, draft.action !== 'NoSignature' && draft.templateId === t.id)),
      choice('none', 'Aucune signature', 'Comptes techniques, adresses d\'envoi automatique…', draft.action === 'NoSignature'));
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
    if (t.kind === 'All') {
      const n = state.directory.filter((p) => p.enabled !== false).length;
      targetBox.replaceChildren(h('p', { class: 'muted small-text', text: 'Toutes les personnes actives de l\'annuaire (' + n + '), sauf celles concernées par une affectation plus prioritaire.' }));
      return;
    }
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
      ? picker({ id: 'target-search', label: 'Groupe', placeholder: 'Rechercher un groupe (ex. Conservatoire)…', search: searchGroups, onPick: (item) => { draft.target.value = item.value; drawTarget(); changed(); focusAfterPick(); } })
      : picker({
        id: 'target-search', label: 'Personne ou adresse', placeholder: 'Nom ou adresse e-mail…', search: searchPeople,
        freeText: (q) => (looksLikeAddress(q) ? { value: q.toLowerCase(), label: 'Utiliser l\'adresse « ' + q + ' »', hint: 'adresse saisie', kind: 'User' } : null),
        onPick: (item) => { draft.target.value = item.value; drawTarget(); changed(); focusAfterPick(); },
        help: 'Une adresse qui n\'est pas dans l\'annuaire (boîte partagée…) peut aussi être saisie en entier.',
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
  const checkDates = h('button', { type: 'button', id: 'check-dates', text: 'Vérifier 3 dates : veille, premier jour, lendemain de la fin', onclick: () => runTimeline() });
  function drawPeriodKinds() {
    periodKinds.replaceChildren(...[['always', 'Tout le temps'], ['period', 'Pendant une période (campagne, salon, congés…)']].map(([kind, label]) => {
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
    if (!periodMode) { periodBox.replaceChildren(h('p', { class: 'muted small-text', text: 'L\'affectation s\'applique tant qu\'elle est active.' })); return; }
    periodBox.replaceChildren(
      h('div', { class: 'row period-fields' },
        h('div', { class: 'field' }, h('label', { for: 'rule-from', text: 'Premier jour (inclus)' }), fromInput),
        h('div', { class: 'field' }, h('label', { for: 'rule-until', text: 'Dernier jour (inclus)' }), untilInput)),
      fieldError('period'),
      h('p', { class: 'field-help', text: 'La signature habituelle revient toute seule le lendemain du dernier jour, sans republier. Laissez un jour vide pour « à partir du » ou « jusqu\'au ».' }),
      h('div', { class: 'row' }, checkDates),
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
    timelineBox.replaceChildren(h('h4', { tabindex: '-1', id: 'timeline-title', text: 'Qui reçoit quoi à ces dates (' + subjectText(draft.target).toLowerCase() + ')' }), timelineView(t, dates, { signature: draft.action === 'NoSignature' ? 'aucune signature' : templateName(draft.templateId) }));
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
      : h('p', { class: 'muted small-text', text: 'Aucune exception.' });
    const pick = picker({
      id: 'exclusion-search', label: 'Exclure une personne, une adresse ou un groupe', placeholder: 'Nom, adresse ou groupe…',
      search: (q) => [...searchGroups(q).map((g) => ({ ...g, label: 'Groupe ' + g.label })), ...searchPeople(q)],
      freeText: (q) => (looksLikeAddress(q) ? { value: q.toLowerCase(), label: 'Exclure l\'adresse « ' + q + ' »', hint: 'adresse saisie', kind: 'User' } : null),
      onPick: (item) => {
        if (draft.exclusions.some((e) => e.kind === item.kind && fold(e.value) === fold(item.value))) { notify('Cette exception existe déjà.', { kind: 'warning' }); return; }
        draft.exclusions.push({ kind: item.kind, value: item.value });
        drawExceptions();
        changed();
        const inp = exceptionsBox.querySelector('input'); if (inp) inp.focus();
      },
      help: 'Une personne exclue n\'est pas concernée par cette affectation : c\'est l\'affectation suivante de la liste qui décide pour elle.',
    });
    exceptionsBox.replaceChildren(chips, pick);
  }

  // ---------- étape 5 : nom, priorité, avancé ----------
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
    const [c, diff] = await Promise.all([coverageFor(list, position, ref.date), compareRules(saved, list)]);
    if (token !== verifyToken) return;
    coverageBox.replaceChildren(gapView(c, draft, { dateLabel: ref.label, signature: templateName(draft.templateId), savedId: original && !dirty() ? original.id : null, date: ref.date }));
    changesBox.replaceChildren(
      h('h3', { text: original ? 'Ce qui change par rapport à l\'affectation enregistrée' : 'Ce qui change avec cette nouvelle affectation' }),
      changesView(diff, { empty: original ? 'Aucune personne ne change de signature avec ces modifications.' : 'Aucune personne ne change de signature (une affectation plus prioritaire les concerne déjà toutes ?).' }));
  }, 350);

  function changed() {
    if (!nameTouched) { draft.name = autoName(draft); nameInput.value = draft.name; }
    sentenceBox.replaceChildren(sentence(draft, { className: 'assign-sentence big' }));
    drawTemplateLink();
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

  // ---------- mise en page ----------
  const step = (id, number, title, help, ...content) => h('section', { class: 'card stack form-step', id, 'aria-labelledby': id + '-title', tabindex: '-1' },
    h('h2', { id: id + '-title' }, h('span', { class: 'step-number', 'aria-hidden': 'true', text: String(number) }), h('span', { text: title })),
    help ? h('p', { class: 'muted small-text', text: help }) : null,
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
        h('p', { class: 'muted', text: 'Choisissez la signature, la population et, si besoin, une période. La vérification à droite est calculée sur votre saisie, avant tout enregistrement.' }))),
    errorBox,
    h('div', { class: 'rule-form-layout' },
      h('div', { class: 'stack rule-form-steps' },
        step('step-sig', 1, 'Quelle signature ?', null, sigFilter, sigList, fieldError('signature'), templateLink),
        step('step-who', 2, 'Pour qui ?', null, targetKinds, targetBox),
        step('step-when', 3, 'Quand ?', null, periodKinds, periodBox),
        step('step-except', 4, 'Exceptions (facultatif)', null, exceptionsBox),
        step('step-name', 5, 'Nom et priorité', null,
          h('div', { class: 'field' }, h('label', { for: 'rule-name', text: 'Nom de l\'affectation' }), nameInput, fieldError('name'), h('p', { class: 'field-help', text: 'Proposé automatiquement ; vous pouvez le changer.' })),
          h('div', { class: 'field' }, h('label', { for: 'rule-position', text: 'Priorité (place dans la liste)' }), positionSelect,
            h('p', { class: 'field-help', text: 'Si une personne est concernée par plusieurs affectations, c\'est la plus prioritaire (la plus haute dans la liste) qui décide.' })),
          h('details', { class: 'advanced' }, h('summary', { text: 'Réglages avancés' }),
            h('div', { class: 'stack' }, h('h3', { class: 'small-title', text: 'Verrouillage' }), lockBox,
              h('label', { class: 'checkbox-row', for: 'rule-enabled' }, enabledInput, h('span', { text: 'Affectation active (décochez pour la mettre de côté sans la supprimer)' }))))),
        h('div', { class: 'row form-actions' },
          h('a', { class: 'btn-link', href: '#/rules', text: 'Annuler' }),
          original ? h('button', { type: 'button', class: 'danger', text: 'Supprimer cette affectation', onclick: removeFromForm }) : null,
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

