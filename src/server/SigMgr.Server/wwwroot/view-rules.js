import { state, h, api, toast, issuesList, groupsFromDirectory, personName, refreshStatus, debounce, isoToday, frDate } from './core.js';

// ---------- vue : règles ----------
// L'ordre d'affichage EST l'ordre d'évaluation : la priorité enregistrée est recalculée (10, 20, 30…) à chaque
// déplacement et à l'enregistrement. Rien n'est inséré par innerHTML.

export async function renderRules(main) {
  const rules = state.rules
    .map((r) => ({ ...r, target: { ...r.target }, exclusions: (r.exclusions || []).map((e) => ({ ...e })) }))
    .sort((a, b) => (a.priority - b.priority) || String(a.id).localeCompare(String(b.id)));
  const groups = groupsFromDirectory();
  const people = state.directory;
  const templates = state.templates;
  const day = state.previewDate || isoToday();
  const issuesBox = h('div');
  const tbody = h('tbody');
  const live = h('div', { class: 'sr-only', 'aria-live': 'polite', id: 'rules-live' });
  const detail = h('section', { class: 'card stack rule-detail', id: 'rule-detail', hidden: true, 'aria-label': 'Détails de la règle' });
  let coverage = new Map(); // règle (objet) → couverture
  let selected = null;
  let dragged = null;

  const label = (rule) => (rule.name || '').trim() || 'Règle sans nom';
  const renumber = () => rules.forEach((r, i) => { r.priority = (i + 1) * 10; });
  const personByKey = (value) => people.find((p) => p.email === value || p.id === value || (p.aliases || []).includes(value));
  const targetText = (t) => {
    if (!t || t.kind === 'All') return 'Tous les utilisateurs';
    if (t.kind === 'Group') return 'Groupe « ' + (t.value || '?') + ' »';
    const p = personByKey(t.value);
    return p ? personName(p) + ' (' + p.email + ')' : (t.value || '?');
  };

  function targetControls(rule) {
    const kind = h('select', { 'aria-label': 'Pour qui' }, h('option', { value: 'All', text: 'Tous les utilisateurs' }), h('option', { value: 'Group', text: 'Un groupe' }), h('option', { value: 'User', text: 'Une personne / adresse' }));
    kind.value = rule.target.kind;
    const valueBox = h('div');
    const drawValue = () => {
      if (rule.target.kind === 'All') { valueBox.replaceChildren(); return; }
      const options = rule.target.kind === 'Group'
        ? groups.map((g) => h('option', { value: g, text: g }))
        : people.map((p) => h('option', { value: p.email, text: personName(p) + ' (' + p.email + ')' }));
      const sel = h('select', { 'aria-label': rule.target.kind === 'Group' ? 'Groupe' : 'Personne' }, h('option', { value: '', text: 'Choisir…' }), options);
      sel.value = rule.target.value || '';
      sel.addEventListener('change', () => { rule.target.value = sel.value; changed(); });
      valueBox.replaceChildren(sel);
    };
    kind.addEventListener('change', () => { rule.target.kind = kind.value; rule.target.value = null; drawValue(); changed(); });
    drawValue();
    return h('div', { class: 'stack' }, kind, valueBox);
  }

  // ---------- ordre : glisser-déposer, flèches, boutons ----------

  function move(from, to, focusHandle) {
    if (to < 0 || to >= rules.length || from === to) return;
    const [rule] = rules.splice(from, 1);
    rules.splice(to, 0, rule);
    renumber();
    draw();
    live.textContent = 'Règle « ' + label(rule) + ' » déplacée en position ' + (to + 1) + ' sur ' + rules.length + '.';
    if (focusHandle) {
      const handle = tbody.querySelectorAll('.drag-handle')[to];
      if (handle) handle.focus();
    }
    changed();
  }

  function orderCell(rule, index) {
    const handle = h('button', {
      type: 'button', class: 'drag-handle', text: '⠿',
      'aria-label': 'Déplacer la règle « ' + label(rule) + ' » (position ' + (index + 1) + ') : flèches haut et bas',
      title: 'Glisser pour déplacer, ou flèches haut/bas au clavier',
    });
    handle.addEventListener('keydown', (e) => {
      if (e.key === 'ArrowUp') { e.preventDefault(); move(index, index - 1, true); }
      if (e.key === 'ArrowDown') { e.preventDefault(); move(index, index + 1, true); }
    });
    // La ligne ne devient déplaçable qu'à partir de la poignée : les champs restent utilisables normalement.
    handle.addEventListener('pointerdown', () => { handle.closest('tr').draggable = true; });
    const up = h('button', { type: 'button', class: 'small move', text: '↑', 'aria-label': 'Monter la règle « ' + label(rule) + ' »', disabled: index === 0, onclick: () => move(index, index - 1) });
    const down = h('button', { type: 'button', class: 'small move', text: '↓', 'aria-label': 'Descendre la règle « ' + label(rule) + ' »', disabled: index === rules.length - 1, onclick: () => move(index, index + 1) });
    return h('div', { class: 'rule-order' }, handle, h('span', { class: 'rule-pos', text: String(index + 1) }), h('span', { class: 'move-buttons' }, up, down));
  }

  function attachDrag(tr, index) {
    tr.addEventListener('dragstart', (e) => {
      dragged = index;
      tr.classList.add('dragging');
      e.dataTransfer.effectAllowed = 'move';
      e.dataTransfer.setData('text/plain', String(index));
    });
    tr.addEventListener('dragend', () => { tr.draggable = false; tr.classList.remove('dragging'); dragged = null; tbody.querySelectorAll('.drop-target').forEach((r) => r.classList.remove('drop-target')); });
    tr.addEventListener('dragover', (e) => { if (dragged === null) return; e.preventDefault(); tr.classList.add('drop-target'); });
    tr.addEventListener('dragleave', () => tr.classList.remove('drop-target'));
    tr.addEventListener('drop', (e) => {
      e.preventDefault();
      const from = dragged;
      dragged = null;
      if (from !== null) move(from, index);
    });
  }

  // ---------- tableau ----------

  function badges(rule) {
    const c = coverage.get(rule);
    const list = [];
    if (c) {
      const n = c.applied.length;
      list.push(h('button', { type: 'button', class: 'link-button rule-who', onclick: () => select(rule), text: c.active ? '→ ' + n + ' personne' + (n > 1 ? 's' : '') : '→ inactive à cette date' }));
    }
    if (rule.exclusions.length) list.push(h('span', { class: 'pill', text: rule.exclusions.length + ' exception' + (rule.exclusions.length > 1 ? 's' : '') }));
    if (rule.validFrom || rule.validUntil) list.push(h('span', { class: 'pill warning', text: 'Temporaire' }));
    if (rule.enabled === false) list.push(h('span', { class: 'pill none', text: 'Désactivée' }));
    return h('div', { class: 'rule-badges' }, list);
  }

  function draw() {
    tbody.replaceChildren(...rules.map((rule, index) => {
      const name = h('input', { type: 'text', value: rule.name, 'aria-label': 'Nom de la règle' });
      name.addEventListener('input', () => { rule.name = name.value; changedSoon(); });
      const action = h('select', { 'aria-label': 'Signature' }, templates.map((t) => h('option', { value: 't:' + t.id, text: t.name })), h('option', { value: 'none', text: '— Aucune signature —' }));
      action.value = rule.action === 'NoSignature' ? 'none' : 't:' + rule.templateId;
      action.addEventListener('change', () => {
        if (action.value === 'none') { rule.action = 'NoSignature'; rule.templateId = null; } else { rule.action = 'ApplyTemplate'; rule.templateId = action.value.slice(2); }
        changed();
      });
      const lock = h('select', { 'aria-label': 'Verrouillage' }, h('option', { value: 'Enforced', text: 'Imposée' }), h('option', { value: 'FillOnly', text: 'Remplie seulement' }));
      lock.value = rule.lock || 'Enforced';
      lock.addEventListener('change', () => { rule.lock = lock.value; });
      const from = h('input', { type: 'date', value: rule.validFrom || '', 'aria-label': 'Début de la période' });
      const until = h('input', { type: 'date', value: rule.validUntil || '', 'aria-label': 'Fin de la période' });
      from.addEventListener('change', () => { rule.validFrom = from.value || null; changed(); });
      until.addEventListener('change', () => { rule.validUntil = until.value || null; changed(); });
      const period = h('div', { class: 'period' }, h('span', { class: 'muted small-text', text: 'du' }), from, h('span', { class: 'muted small-text', text: 'au' }), until);
      const enabled = h('input', { type: 'checkbox', checked: rule.enabled !== false, 'aria-label': 'Règle active' });
      enabled.addEventListener('change', () => { rule.enabled = enabled.checked; changed(); });
      const tr = h('tr', { class: [rule === selected ? 'selected' : '', rule.enabled === false ? 'rule-off' : ''].join(' ').trim() || null, 'data-rule-index': String(index) },
        h('td', {}, orderCell(rule, index)),
        h('td', {}, name, badges(rule)),
        h('td', {}, targetControls(rule)),
        h('td', {}, action),
        h('td', {}, period),
        h('td', {}, lock),
        h('td', {}, enabled),
        h('td', {}, h('div', { class: 'row rule-actions' },
          h('button', { type: 'button', class: 'small', 'aria-label': 'Détails de la règle « ' + label(rule) + ' » (exceptions, pour qui)', onclick: () => select(rule), text: 'Détails' }),
          h('button', { type: 'button', class: 'small', 'aria-label': 'Dupliquer la règle « ' + label(rule) + ' »', onclick: () => duplicate(index), text: 'Dupliquer' }),
          h('button', { type: 'button', class: 'small danger', 'aria-label': 'Supprimer la règle', onclick: () => remove(index), text: '✕' }))));
      attachDrag(tr, index);
      return tr;
    }));
  }

  // ---------- détails : exceptions et « pour qui » ----------

  function select(rule) {
    selected = rule;
    tbody.querySelectorAll('tr').forEach((tr, i) => tr.classList.toggle('selected', rules[i] === rule));
    drawDetail();
    detail.hidden = false;
    detail.scrollIntoView({ block: 'nearest' });
    const heading = detail.querySelector('h2');
    if (heading) heading.focus();
  }

  function exclusionsEditor(rule) {
    const list = rule.exclusions.length
      ? h('ul', { class: 'chips exclusion-list' }, rule.exclusions.map((e, i) => h('li', { class: 'chip-static' },
        h('span', { text: targetText(e) }),
        h('button', { type: 'button', class: 'chip-remove', 'aria-label': 'Retirer l\'exception ' + targetText(e), text: '✕', onclick: () => { rule.exclusions.splice(i, 1); changed(); drawDetail(); draw(); } }))))
      : h('p', { class: 'muted', text: 'Aucune exception : la règle concerne tout son public.' });
    const kind = h('select', { 'aria-label': 'Type d\'exception', id: 'exclusion-kind' }, h('option', { value: 'User', text: 'Une personne' }), h('option', { value: 'Group', text: 'Un groupe' }));
    const value = h('select', { 'aria-label': 'Personne ou groupe à exclure', id: 'exclusion-value' });
    const fill = () => {
      const options = kind.value === 'Group'
        ? groups.map((g) => h('option', { value: g, text: g }))
        : people.map((p) => h('option', { value: p.email, text: personName(p) + ' (' + p.email + ')' }));
      value.replaceChildren(h('option', { value: '', text: 'Choisir…' }), ...options);
    };
    kind.addEventListener('change', fill);
    fill();
    const add = h('button', {
      type: 'button', text: 'Ajouter l\'exception', id: 'exclusion-add',
      onclick: () => {
        if (!value.value) { toast('Choisissez la personne ou le groupe à exclure.', true); return; }
        if (rule.exclusions.some((e) => e.kind === kind.value && e.value === value.value)) { toast('Cette exception existe déjà.', true); return; }
        rule.exclusions.push({ kind: kind.value, value: value.value });
        changed();
        drawDetail();
        draw();
      },
    });
    return h('div', { class: 'stack' },
      h('h3', { text: 'Exceptions (personnes ou groupes exclus)' }),
      h('p', { class: 'muted small-text', text: 'Une personne exclue n\'est pas concernée par cette règle : c\'est la règle suivante qui décide pour elle.' }),
      list,
      h('div', { class: 'row exclusion-add' }, kind, value, add));
  }

  function peopleList(items, empty) {
    if (!items.length) return h('p', { class: 'muted small-text', text: empty });
    return h('ul', { class: 'people-list' }, items.map((item) => h('li', {}, item)));
  }

  function coverageView(rule) {
    const c = coverage.get(rule);
    const when = day === isoToday() ? 'aujourd\'hui' : 'le ' + frDate(day);
    if (!c) return h('p', { class: 'muted', text: 'Calcul en cours…' });
    const who = (p) => [h('strong', { text: p.name }), ' ', h('span', { class: 'muted small-text', text: p.email })];
    const parts = [h('h3', { text: 'Pour qui cette règle s\'applique (' + when + ')' })];
    if (!c.active) {
      parts.push(h('p', { class: 'warning-box', text: rule.enabled === false ? 'Règle désactivée : elle ne s\'applique à personne.' : 'Signature temporaire hors de sa période à cette date : elle ne s\'applique à personne.' }));
    }
    parts.push(
      h('h4', { text: 'Reçoivent cette signature : ' + c.applied.length }),
      peopleList(c.applied.map(who), 'Personne pour l\'instant.'),
      h('h4', { text: (c.active ? 'Concernées, mais servies par une règle placée avant : ' : 'Concernées si la règle était active : ') + c.shadowed.length }),
      peopleList(c.shadowed.map((s) => [...who(s.person), s.decidedBy ? h('span', { class: 'small-text', text: ' → règle « ' + s.decidedBy + ' »' }) : '']), 'Aucune.'),
      h('h4', { text: 'Exclues par une exception : ' + c.excluded.length }),
      peopleList(c.excluded.map(who), 'Aucune.'));
    if (rule.id) parts.push(h('a', { class: 'date-link', href: '#/result/rule:' + encodeURIComponent(rule.id), text: 'Voir ces personnes dans « Qui reçoit quoi »' }));
    return h('div', { class: 'stack', id: 'rule-coverage' }, parts);
  }

  function drawDetail() {
    if (!selected || !rules.includes(selected)) { detail.hidden = true; selected = null; return; }
    const rule = selected;
    const index = rules.indexOf(rule);
    detail.replaceChildren(
      h('div', { class: 'detail-head' },
        h('h2', { tabindex: '-1', text: 'Règle n° ' + (index + 1) + ' — ' + label(rule) }),
        h('div', { class: 'row' },
          h('button', { type: 'button', class: 'small', onclick: () => duplicate(index), text: 'Dupliquer' }),
          h('button', { type: 'button', class: 'small', onclick: () => { selected = null; detail.hidden = true; draw(); }, text: 'Fermer' }))),
      h('p', { class: 'muted', text: 'Vise : ' + targetText(rule.target) + (rule.enabled === false ? ' · désactivée' : '') }),
      h('div', { class: 'grid-2' }, exclusionsEditor(rule), coverageView(rule)),
      h('p', { class: 'muted small-text', text: 'Les changements (exceptions comprises) ne comptent qu\'après « Enregistrer les règles », puis « Publier ».' }));
  }

  // ---------- actions ----------

  function add() {
    // Nouvelle règle placée juste avant la dernière règle « Tous les utilisateurs » (la règle par défaut).
    let at = rules.length;
    for (let i = rules.length - 1; i >= 0; i--) { if (rules[i].target.kind === 'All' && rules[i].enabled !== false) { at = i; break; } }
    rules.splice(at, 0, { id: '', name: 'Nouvelle règle', priority: 0, enabled: true, target: { kind: 'Group', value: groups[0] || null }, exclusions: [], action: 'ApplyTemplate', templateId: templates[0] && templates[0].id, lock: 'Enforced' });
    renumber();
    draw();
    changed();
  }

  function duplicate(index) {
    const source = rules[index];
    const copy = { ...source, id: '', name: label(source) + ' (copie)', target: { ...source.target }, exclusions: source.exclusions.map((e) => ({ ...e })) };
    rules.splice(index + 1, 0, copy);
    renumber();
    draw();
    select(copy);
    live.textContent = 'Règle dupliquée : « ' + copy.name + ' », position ' + (index + 2) + '.';
    changed();
  }

  function remove(index) {
    const [rule] = rules.splice(index, 1);
    if (rule === selected) selected = null;
    renumber();
    draw();
    drawDetail();
    changed();
  }

  async function save() {
    renumber();
    const r = await api('PUT', '/api/rules', rules);
    if (!r.ok) { toast((r.data && r.data.message) || 'Enregistrement impossible.', true); return; }
    state.rules = r.data.rules;
    // Identifiants attribués par le serveur (règles nouvelles ou dupliquées) : même ordre.
    const saved = [...r.data.rules].sort((a, b) => a.priority - b.priority);
    saved.forEach((s, i) => { if (rules[i]) rules[i].id = s.id; });
    showIssues(r.data.issues);
    const errors = (r.data.issues || []).filter((i) => i.severity === 'Error');
    toast(errors.length ? 'Règles enregistrées, mais ' + errors.length + ' erreur(s) empêcheront la publication.' : 'Règles enregistrées.', errors.length > 0);
    draw();
    drawDetail();
    await refreshStatus();
  }

  function showIssues(issues) {
    const byId = new Map(rules.filter((r) => r.id).map((r) => [r.id, r]));
    issuesBox.replaceChildren(issuesList((issues || []).map((i) => ({ severity: i.severity, message: i.message, subject: i.ruleId && byId.has(i.ruleId) ? 'Règle « ' + label(byId.get(i.ruleId)) + ' »' : (i.ruleId ? 'Règle ' + i.ruleId : 'Règles') }))));
  }

  // « Pour qui » : recalculé sur le brouillon affiché (avant enregistrement).
  async function refreshCoverage() {
    renumber();
    const r = await api('POST', '/api/rules/coverage', { rules, date: day });
    if (!r.ok) return;
    coverage = new Map();
    for (const c of r.data) if (rules[c.index]) coverage.set(rules[c.index], c);
    tbody.querySelectorAll('tr').forEach((tr, i) => {
      const box = tr.querySelector('.rule-badges');
      if (box && rules[i]) box.replaceWith(badges(rules[i]));
    });
    if (selected && !detail.hidden) {
      const old = detail.querySelector('#rule-coverage');
      if (old) old.replaceWith(coverageView(selected));
    }
  }
  const changedSoon = debounce(refreshCoverage, 600);
  function changed() { changedSoon(); }

  const initial = await api('GET', '/api/rules');
  showIssues(initial.data && initial.data.issues);
  renumber();
  draw();
  main.replaceChildren(
    h('div', { class: 'page-head' },
      h('div', {}, h('h1', { text: 'Règles' }),
        h('p', { class: 'muted', text: 'Une règle dit quelle signature reçoit qui : tout le monde, un groupe ou une personne.' }),
        h('p', { class: 'muted', text: 'Signature temporaire (salon, congés, campagne…) : indiquez une période ; la règle ne s\'applique que ces jours-là (dates incluses) et la signature habituelle revient ensuite toute seule, sans republier.' })),
      h('div', { class: 'row' }, h('button', { type: 'button', onclick: add, text: '+ Ajouter une règle' }), h('button', { type: 'button', class: 'primary', onclick: save, text: 'Enregistrer les règles' }))),
    h('details', { class: 'card order-help', open: true },
      h('summary', { text: 'Comment l\'ordre des règles fonctionne' }),
      h('ol', { class: 'steps' },
        h('li', { text: 'Pour chaque personne, les règles sont lues de haut en bas.' }),
        h('li', { text: 'La première règle qui la concerne (et dont elle n\'est pas exclue par une exception) décide de sa signature ; les suivantes sont ignorées pour elle.' }),
        h('li', { text: 'Une règle désactivée, ou temporaire en dehors de sa période, est sautée.' }),
        h('li', { text: 'Gardez « Tous les utilisateurs » tout en bas : c\'est la règle par défaut, pour tous ceux qu\'aucune autre règle ne concerne.' })),
      h('p', { class: 'muted small-text', text: 'Pour changer l\'ordre : faites glisser la poignée ⠿, utilisez les boutons ↑ ↓, ou placez-vous sur la poignée et appuyez sur les flèches haut/bas du clavier.' })),
    h('div', { class: 'table-wrap' }, h('table', { class: 'rules-table' },
      h('thead', {}, h('tr', {}, ['Ordre', 'Nom', 'Pour qui', 'Signature', 'Période (facultatif)', 'Verrouillage', 'Active', ''].map((t) => h('th', { text: t })))),
      tbody)),
    live,
    detail,
    h('div', { class: 'card', style: 'margin-top:16px' }, h('h3', { text: 'Vérifications' }), issuesBox));
  refreshCoverage();
}
